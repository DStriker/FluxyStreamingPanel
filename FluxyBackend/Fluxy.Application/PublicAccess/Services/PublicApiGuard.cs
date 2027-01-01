using System.Net;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Models;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.PublicAccess.Utils;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Requests.Utils;
using Fluxy.Core.Settings.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// The shared public-API guard: blacklist -> RequireUserAgent -> subscription access ->
    /// throttle transition, with one neutral refusal reason and one failure row per refusal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Blacklisted requests short-circuit with no throttle-window interaction. Invalid or
    /// incomplete requests (missing required user agent, malformed/unknown/missing access
    /// identifier) open or advance the suspicious window; when that transition triggers the ban
    /// the single recorded reason is <c>rate_limited</c>. Valid-identity denials (expired/blocked
    /// subscription or a restriction) never open a new window, but while a window is active they
    /// count like every other request. A valid request counts only while a window is active.
    /// </para>
    /// <para>
    /// Throttle store failures fail closed; blacklist read failures fail open with a metric and
    /// warning. GeoIP unavailability disables only the ISP blacklist match and country/provider
    /// lock denial, never the other rules.
    /// </para>
    /// </remarks>
    public sealed class PublicApiGuard : IPublicApiGuard
    {
        private readonly IOptions<PublicApiOptions> _options;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IBlacklistEntryRepository _entries;
        private readonly IPublicApiAccessResolver _access;
        private readonly IPublicApiThrottleService _throttle;
        private readonly IApiRequestFailureRecorder _recorder;
        private readonly IPublicApiFirewallService _firewall;
        private readonly IGeoIpResolver _geoIp;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiGuard> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiGuard"/> class.
        /// </summary>
        /// <param name="options">Trusted-proxy configuration.</param>
        /// <param name="settings">Settings snapshot supplying RequireUserAgent.</param>
        /// <param name="entries">Blacklist repository.</param>
        /// <param name="access">Subscription access resolver.</param>
        /// <param name="throttle">Sliding-window throttle service.</param>
        /// <param name="recorder">Best-effort refusal journal recorder.</param>
        /// <param name="firewall">Host firewall service used for lazy expiry cleanup.</param>
        /// <param name="geoIp">GeoIP resolver used for ISP blacklist matching.</param>
        /// <param name="time">Clock the guard evaluates windows and expiries against.</param>
        /// <param name="logger">Logger rule and infrastructure decisions are reported to.</param>
        public PublicApiGuard(
            IOptions<PublicApiOptions> options,
            ISettingsSnapshotProvider settings,
            IBlacklistEntryRepository entries,
            IPublicApiAccessResolver access,
            IPublicApiThrottleService throttle,
            IApiRequestFailureRecorder recorder,
            IPublicApiFirewallService firewall,
            IGeoIpResolver geoIp,
            TimeProvider time,
            ILogger<PublicApiGuard> logger)
        {
            _options = options;
            _settings = settings;
            _entries = entries;
            _access = access;
            _throttle = throttle;
            _recorder = recorder;
            _firewall = firewall;
            _geoIp = geoIp;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<PublicApiGuardDecision> EvaluateAsync(
            PublicApiGuardRequest request,
            CancellationToken cancellationToken = default)
        {
            var clientAddress = PublicApiClientAddress.Resolve(
                request.RemoteAddress,
                request.ForwardedFor,
                _options.Value.TrustedProxies);
            var now = _time.GetUtcNow();

            await CleanupExpiredAsync(now, cancellationToken);

            var matched = await FindBlacklistMatchAsync(request, clientAddress, now, cancellationToken);

            if (matched is not null)
            {
                await TryIncrementAttemptsAsync(matched.Id, cancellationToken);

                return await RefuseAsync(
                    request,
                    clientAddress,
                    ApiRequestFailureReason.Blacklisted,
                    subscriptionId: null,
                    effectiveStbLock: null,
                    cancellationToken);
            }

            if (_settings.ApplicationSnapshot.RequireUserAgent
                && string.IsNullOrWhiteSpace(request.UserAgent))
            {
                return await RefuseWithThrottleAsync(
                    request,
                    clientAddress,
                    ApiRequestFailureReason.UserAgentRequired,
                    openWindow: true,
                    subscriptionId: null,
                    effectiveStbLock: null,
                    cancellationToken);
            }

            var access = await _access.ResolveAsync(request, clientAddress, cancellationToken);

            if (!access.Allowed)
            {
                return await RefuseWithThrottleAsync(
                    request,
                    clientAddress,
                    access.Reason ?? ApiRequestFailureReason.AuthFailed,
                    openWindow: access.IsInvalidIncomplete,
                    access.SubscriptionId,
                    access.EffectiveStbLock,
                    cancellationToken);
            }

            var action = await _throttle.ObserveAsync(
                clientAddress,
                openWindow: access.OpenSuspiciousWindow,
                cancellationToken);

            if (action is not PublicApiThrottleAction.Allowed)
            {
                return await RefuseAsync(
                    request,
                    clientAddress,
                    ApiRequestFailureReason.RateLimited,
                    access.SubscriptionId,
                    access.EffectiveStbLock,
                    cancellationToken);
            }

            return PublicApiGuardDecision.Permit(
                access.SubscriptionId,
                access.EffectiveStbLock,
                clientAddress);
        }

        /// <summary>
        /// Lazily removes expired automatic entries and reconciles the firewall only when an
        /// expired IP rule was among them.
        /// </summary>
        private async Task CleanupExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            try
            {
                var removed = await _entries.RemoveExpiredAsync(now, cancellationToken);

                if (removed.Any(entry => entry.Type is BlacklistType.Ip))
                {
                    await _firewall.ReconcileAsync(cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Blacklist reads/cleanup fail open: an unreadable blacklist does not deny the
                // world, and the next request or reconciliation sweep retries the cleanup.
                _logger.LogWarning(
                    exception,
                    "Expired public-API blacklist entries could not be cleaned up; continuing.");
                PublicApiMetrics.BlacklistReadFailures.Add(1);
            }
        }

        private async Task<BlacklistEntry?> FindBlacklistMatchAsync(
            PublicApiGuardRequest request,
            string clientAddress,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<BlacklistEntry> active;

            try
            {
                active = await _entries.ListActiveAsync(now, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The public-API blacklist could not be read; failing open for this request.");
                PublicApiMetrics.BlacklistReadFailures.Add(1);

                return null;
            }

            if (active.Count == 0)
            {
                return null;
            }

            if (IPAddress.TryParse(clientAddress.Trim(), out _))
            {
                var ipMatch = active.FirstOrDefault(entry =>
                    entry.Type is BlacklistType.Ip
                    && LoginGuardPolicy.AddressesEqual(entry.Value, clientAddress));

                if (ipMatch is not null)
                {
                    return ipMatch;
                }
            }

            var ispEntries = active.Where(entry => entry.Type is BlacklistType.Isp).ToList();

            if (ispEntries.Count > 0)
            {
                var geo = await _geoIp.ResolveAsync(clientAddress, cancellationToken);

                if (geo.IsUnknown || string.IsNullOrWhiteSpace(geo.Organization))
                {
                    _logger.LogWarning(
                        "GeoIP resolution was unavailable for {ClientAddress} while {Count} ISP blacklist " +
                        "entries exist; ISP blacklist matching is skipped for this request.",
                        clientAddress,
                        ispEntries.Count);
                    PublicApiMetrics.GeoIpUnavailable.Add(1);
                }
                else
                {
                    var ispMatch = ispEntries.FirstOrDefault(entry =>
                        string.Equals(entry.Value, geo.Organization, StringComparison.Ordinal));

                    if (ispMatch is not null)
                    {
                        return ispMatch;
                    }
                }
            }

            if (!string.IsNullOrEmpty(request.UserAgent))
            {
                var agentMatch = active.FirstOrDefault(entry =>
                    entry.Type is BlacklistType.UserAgent
                    && string.Equals(entry.Value, request.UserAgent, StringComparison.Ordinal));

                if (agentMatch is not null)
                {
                    return agentMatch;
                }
            }

            return null;
        }

        private async Task TryIncrementAttemptsAsync(Guid id, CancellationToken cancellationToken)
        {
            try
            {
                await _entries.IncrementBlockedAttemptsAsync(id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // The refusal stands even when the counter update failed; the failure is logged.
                _logger.LogWarning(
                    exception,
                    "The blocked-attempts counter for blacklist entry {EntryId} could not be incremented.",
                    id);
            }
        }

        private async Task<PublicApiGuardDecision> RefuseWithThrottleAsync(
            PublicApiGuardRequest request,
            string clientAddress,
            ApiRequestFailureReason reason,
            bool openWindow,
            Guid? subscriptionId,
            bool? effectiveStbLock,
            CancellationToken cancellationToken)
        {
            var action = await _throttle.ObserveAsync(clientAddress, openWindow, cancellationToken);

            var finalReason = action is PublicApiThrottleAction.Allowed
                ? reason
                : ApiRequestFailureReason.RateLimited;

            return await RefuseAsync(
                request,
                clientAddress,
                finalReason,
                subscriptionId,
                effectiveStbLock,
                cancellationToken);
        }

        private async Task<PublicApiGuardDecision> RefuseAsync(
            PublicApiGuardRequest request,
            string clientAddress,
            ApiRequestFailureReason reason,
            Guid? subscriptionId,
            bool? effectiveStbLock,
            CancellationToken cancellationToken)
        {
            PublicApiMetrics.Refusals.Add(
                1,
                new KeyValuePair<string, object?>("reason", ApiRequestFailureReasons.WireName(reason)));

            await _recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = clientAddress,
                    SubscriptionData = AccessParameterOf(request),
                    Reason = reason,
                    Description = PublicApiDescriptions.Describe(reason)
                },
                cancellationToken);

            return PublicApiGuardDecision.Refuse(
                reason,
                subscriptionId,
                effectiveStbLock,
                clientAddress);
        }

        private static string? AccessParameterOf(PublicApiGuardRequest request)
            => request.AccessKind is PublicApiAccessKind.Portal
                ? request.MagMac
                : request.PlaylistId ?? request.MagMac ?? request.PlayToken;
    }
}
