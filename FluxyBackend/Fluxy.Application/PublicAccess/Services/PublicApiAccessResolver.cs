using System.Net;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.PublicAccess.Utils;
using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// Resolves one public subscription by playlist id, MAG MAC or play token and enforces its
    /// status and restrictions.
    /// </summary>
    /// <remarks>
    /// Effective flags follow the existing plan derivation: a plan-attached country lock is
    /// <c>!AllowMultipleCountries</c> and a plan-attached STB lock is <c>StrictStbDeviceId</c>,
    /// while a plan-less subscription uses its stored flags. The provider lock has no plan
    /// counterpart and is always the stored flag. STB lock is computed and recorded only; P0 does
    /// not enforce it.
    /// </remarks>
    public sealed class PublicApiAccessResolver : IPublicApiAccessResolver
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IPortalSessionStore _portalSessions;
        private readonly IGeoIpResolver _geoIp;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiAccessResolver> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiAccessResolver"/> class.
        /// </summary>
        /// <param name="subscriptions">Repository the public-access row is read from.</param>
        /// <param name="portalSessions">Redis session store inspected by the Portal classification.</param>
        /// <param name="geoIp">Resolver used for the country/provider locks.</param>
        /// <param name="time">Clock the status and pin lifecycle are evaluated against.</param>
        /// <param name="logger">Logger GeoIP and pin lifecycle warnings are reported to.</param>
        public PublicApiAccessResolver(
            ISubscriptionRepository subscriptions,
            IPortalSessionStore portalSessions,
            IGeoIpResolver geoIp,
            TimeProvider time,
            ILogger<PublicApiAccessResolver> logger)
        {
            _subscriptions = subscriptions;
            _portalSessions = portalSessions;
            _geoIp = geoIp;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<PublicApiAccessOutcome> ResolveAsync(
            PublicApiGuardRequest request,
            string clientAddress,
            CancellationToken cancellationToken = default)
        {
            if (request.AccessKind is PublicApiAccessKind.Portal)
            {
                return await ResolvePortalAsync(request, cancellationToken);
            }

            SubscriptionPublicAccessRow? row;

            switch (request.AccessKind)
            {
                case PublicApiAccessKind.None:
                    return PublicApiAccessOutcome.NoIdentity();

                case PublicApiAccessKind.PlaylistId:
                {
                    // Deliberately not trimmed: EpgGuideService validates the raw route value,
                    // so a padded id must classify as an unknown/invalid identifier.
                    var playlistId = request.PlaylistId;
                    if (string.IsNullOrWhiteSpace(playlistId))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    if (!SubscriptionNormalizer.IsPlaylistId(playlistId))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId);
                    }

                    row = await _subscriptions.GetPublicAccessAsync(
                        playlistId,
                        magMac: null,
                        playToken: null,
                        cancellationToken);
                    break;
                }

                case PublicApiAccessKind.Mac:
                {
                    if (string.IsNullOrWhiteSpace(request.MagMac))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    var mac = SubscriptionNormalizer.NormalizeMac(request.MagMac);
                    if (mac is null)
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId);
                    }

                    row = await _subscriptions.GetPublicAccessAsync(
                        playlistId: null,
                        mac,
                        playToken: null,
                        cancellationToken);
                    break;
                }

                case PublicApiAccessKind.PlayToken:
                {
                    var token = request.PlayToken?.Trim();
                    if (string.IsNullOrEmpty(token))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    row = await _subscriptions.GetPublicAccessAsync(
                        playlistId: null,
                        magMac: null,
                        token,
                        cancellationToken);
                    break;
                }

                case PublicApiAccessKind.PlaylistIdOrMac:
                {
                    // The access segment carries either form: a 32-hex lower-case playlist id
                    // (which ignores any play token) or a MAG MAC that requires a matching
                    // play_token query value. A MAC form that names no row is indistinguishable
                    // from a wrong token, so both answer AuthFailed rather than UnknownId.
                    var access = request.PlaylistId;
                    if (string.IsNullOrWhiteSpace(access))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    if (SubscriptionNormalizer.IsPlaylistId(access))
                    {
                        row = await _subscriptions.GetPublicAccessAsync(
                            access,
                            magMac: null,
                            playToken: null,
                            cancellationToken);
                        break;
                    }

                    var mac = SubscriptionNormalizer.NormalizeMac(access);
                    if (mac is null)
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId);
                    }

                    var token = request.PlayToken?.Trim();
                    if (string.IsNullOrEmpty(token))
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    row = await _subscriptions.GetPublicAccessAsync(
                        playlistId: null,
                        mac,
                        token,
                        cancellationToken);

                    if (row is null)
                    {
                        return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed);
                    }

                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(request),
                        request.AccessKind,
                        "Unknown public API access kind.");
            }

            if (row is null)
            {
                return PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId);
            }

            var effectiveStbLock = row.HasPlan
                ? row.StrictStbDeviceId ?? false
                : row.IsStbLock;
            var effectiveCountryLock = row.HasPlan
                ? !(row.AllowMultipleCountries ?? true)
                : row.IsCountryLock;
            var effectiveIspLock = row.IsIspLock;

            var status = SubscriptionStatusComposition.Compose(
                row.ExpireAt,
                row.OwnerBlocked,
                row.EffectiveTrial,
                _time.GetUtcNow());

            if (request.AllowInactiveSubscription)
            {
                // The base-info exception skips only the Expired/Blocked status gate: every
                // allowlist and lock rule below still applies, and an inactive subscription
                // never writes a new pin.
            }
            else if (status is SubscriptionStatus.Expired)
            {
                return PublicApiAccessOutcome.Denied(
                    ApiRequestFailureReason.SubscriptionExpired,
                    row.Id,
                    effectiveStbLock);
            }
            else if (status is SubscriptionStatus.Blocked)
            {
                return PublicApiAccessOutcome.Denied(
                    ApiRequestFailureReason.UserBlocked,
                    row.Id,
                    effectiveStbLock);
            }

            if (!AllowsAddress(row.IpWhitelist, clientAddress))
            {
                return PublicApiAccessOutcome.Denied(
                    ApiRequestFailureReason.IpRestricted,
                    row.Id,
                    effectiveStbLock);
            }

            if (!AllowsUserAgent(row.UserAgentWhitelist, request.UserAgent))
            {
                return PublicApiAccessOutcome.Denied(
                    ApiRequestFailureReason.UserAgentRestricted,
                    row.Id,
                    effectiveStbLock);
            }

            var outcome = await ApplyLocksAsync(
                row,
                clientAddress,
                effectiveCountryLock,
                effectiveIspLock,
                effectiveStbLock,
                allowNewPin: status is SubscriptionStatus.Active or SubscriptionStatus.Trial,
                cancellationToken);

            return outcome ?? PublicApiAccessOutcome.Permit(row.Id, effectiveStbLock);
        }

        /// <summary>
        /// Classifies suspiciousness of one Portal request without ever enforcing a subscription
        /// status/flag decision: the portal endpoint shapes its own Stalker response. The request
        /// is always allowed to reach the endpoint; a suspicious classification only asks the guard
        /// throttle to open or advance the suspicious window.
        /// </summary>
        private async Task<PublicApiAccessOutcome> ResolvePortalAsync(
            PublicApiGuardRequest request,
            CancellationToken cancellationToken)
        {
            var type = request.PortalType?.Trim().ToLowerInvariant();
            var action = request.PortalAction?.Trim().ToLowerInvariant();
            var handshake = type == "stb" && action == "handshake";
            var isProfileAction = type == "stb" && action == "get_profile";

            if (string.IsNullOrWhiteSpace(request.MagMac))
            {
                return PublicApiAccessOutcome.Portal(openSuspiciousWindow: true);
            }

            var mac = SubscriptionNormalizer.NormalizeMac(request.MagMac);
            if (mac is null)
            {
                return PublicApiAccessOutcome.Portal(openSuspiciousWindow: true);
            }

            var row = await _subscriptions.GetPublicAccessAsync(
                playlistId: null,
                mac,
                playToken: null,
                cancellationToken);

            if (row is null)
            {
                return PublicApiAccessOutcome.Portal(openSuspiciousWindow: true);
            }

            var effectiveStbLock = row.HasPlan
                ? row.StrictStbDeviceId ?? false
                : row.IsStbLock;

            if (handshake)
            {
                // An exact/valid handshake is never suspicious; every handshake always reaches the
                // endpoint (which returns a token regardless of status).
                return PublicApiAccessOutcome.Portal(
                    openSuspiciousWindow: false,
                    row.Id,
                    effectiveStbLock);
            }

            var token = request.PlayToken?.Trim();
            if (string.IsNullOrEmpty(token) || !PortalTokens.IsWellFormedToken(token))
            {
                return PublicApiAccessOutcome.Portal(true, row.Id, effectiveStbLock);
            }

            var tokenHash = PortalTokens.Hash(token);
            var stateAction = isProfileAction
                ? "get_profile"
                : "portal:" + (type ?? string.Empty) + ":" + (action ?? string.Empty);
            var inspection = await _portalSessions.InspectAsync(
                mac,
                tokenHash,
                stateAction,
                cancellationToken);

            // Redis inspection unavailability is not suspicious: the endpoint still fails closed.
            if (inspection.State is PortalSessionState.Unavailable)
            {
                return PublicApiAccessOutcome.Portal(false, row.Id, effectiveStbLock);
            }

            if (inspection.State is not (
                PortalSessionState.PendingForProfile
                or PortalSessionState.Profiled))
            {
                return PublicApiAccessOutcome.Portal(true, row.Id, effectiveStbLock);
            }

            if (inspection.SubscriptionId is null || inspection.SubscriptionId != row.Id)
            {
                return PublicApiAccessOutcome.Portal(true, row.Id, effectiveStbLock);
            }

            var suspicious = false;

            if (effectiveStbLock)
            {
                var configured = row.StbDeviceId?.Trim();

                if (string.IsNullOrEmpty(configured))
                {
                    suspicious = true;
                }
                else if (inspection.State is PortalSessionState.PendingForProfile)
                {
                    var presented = PortalTokens.NormalizeDeviceIdentity(request.PortalDeviceId, null);

                    if (presented is null
                        || !string.Equals(presented, configured, StringComparison.Ordinal))
                    {
                        suspicious = true;
                    }
                }
                else
                {
                    var configuredHash = PortalTokens.HashDeviceIdentity(configured);
                    var bound = inspection.BoundDeviceHash;

                    if (string.IsNullOrEmpty(bound)
                        || !PortalTokens.HashEquals(bound, configuredHash))
                    {
                        suspicious = true;
                    }
                    else
                    {
                        var presented = PortalTokens.NormalizeDeviceIdentity(request.PortalDeviceId, null);

                        if (presented is not null
                            && !string.Equals(presented, configured, StringComparison.Ordinal))
                        {
                            suspicious = true;
                        }
                    }
                }
            }

            return PublicApiAccessOutcome.Portal(suspicious, row.Id, effectiveStbLock);
        }

        /// <summary>
        /// Enforces effective country/provider locks and maintains the pin lifecycle. Returns a
        /// denial outcome when a lock mismatches, or null when the request passes.
        /// </summary>
        private async Task<PublicApiAccessOutcome?> ApplyLocksAsync(
            SubscriptionPublicAccessRow row,
            string clientAddress,
            bool effectiveCountryLock,
            bool effectiveIspLock,
            bool effectiveStbLock,
            bool allowNewPin,
            CancellationToken cancellationToken)
        {
            // Disabling an effective flag clears its stale pin; re-enabling pins again on the next
            // first valid request because the column is null again.
            var clearCountry = !effectiveCountryLock && row.PinnedCountryCode is not null;
            var clearIsp = !effectiveIspLock && row.PinnedIsp is not null;

            if (clearCountry || clearIsp)
            {
                await _subscriptions.ClearPinsAsync(row.Id, clearCountry, clearIsp, cancellationToken);
            }

            if (!effectiveCountryLock && !effectiveIspLock)
            {
                return null;
            }

            var geo = await _geoIp.ResolveAsync(clientAddress, cancellationToken);

            if (geo.IsUnknown)
            {
                _logger.LogWarning(
                    "GeoIP resolution was unavailable for {ClientAddress} while subscription {SubscriptionId} " +
                    "has an active country/provider lock; the lock does not deny this request.",
                    clientAddress,
                    row.Id);
                PublicApiMetrics.GeoIpUnavailable.Add(1);

                return null;
            }

            var geoCountry = LoginGuardPolicy.NormalizeCountry(geo.CountryCode);
            var geoIsp = string.IsNullOrWhiteSpace(geo.Organization) ? null : geo.Organization.Trim();

            var countryPin = row.PinnedCountryCode;
            var ispPin = row.PinnedIsp;

            var pinCountry = allowNewPin && effectiveCountryLock && countryPin is null && geoCountry is not null;
            var pinIsp = allowNewPin && effectiveIspLock && ispPin is null && geoIsp is not null;

            if (pinCountry || pinIsp)
            {
                var pins = await _subscriptions.SetPinsIfUnsetAsync(
                    row.Id,
                    pinCountry ? geoCountry : null,
                    pinIsp ? geoIsp : null,
                    cancellationToken);

                if (pinCountry)
                {
                    countryPin = pins.CountryCode;
                }

                if (pinIsp)
                {
                    ispPin = pins.Isp;
                }
            }

            if (effectiveCountryLock)
            {
                if (geoCountry is null)
                {
                    WarnUnavailableField(row.Id, "country", clientAddress);
                }
                else if (countryPin is not null
                    && !string.Equals(countryPin.Trim(), geoCountry.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return PublicApiAccessOutcome.Denied(
                        ApiRequestFailureReason.CountryRestricted,
                        row.Id,
                        effectiveStbLock);
                }
            }

            if (effectiveIspLock)
            {
                if (geoIsp is null)
                {
                    WarnUnavailableField(row.Id, "provider", clientAddress);
                }
                else if (ispPin is not null
                    && !string.Equals(ispPin.Trim(), geoIsp.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return PublicApiAccessOutcome.Denied(
                        ApiRequestFailureReason.IspRestricted,
                        row.Id,
                        effectiveStbLock);
                }
            }

            return null;
        }

        private void WarnUnavailableField(Guid subscriptionId, string field, string clientAddress)
        {
            _logger.LogWarning(
                "GeoIP returned no {Field} for {ClientAddress} while subscription {SubscriptionId} " +
                "has that lock active; the lock does not deny this request.",
                field,
                clientAddress,
                subscriptionId);
            PublicApiMetrics.GeoIpUnavailable.Add(1);
        }

        private static bool AllowsAddress(IReadOnlyList<string> entries, string clientAddress)
        {
            if (entries.Count == 0)
            {
                return true;
            }

            if (!IPAddress.TryParse(clientAddress.Trim(), out var address))
            {
                return false;
            }

            foreach (var entry in entries)
            {
                var normalized = LoginGuardPolicy.NormalizeIpEntry(entry);

                if (normalized is not null && LoginGuardPolicy.MatchesEntry(normalized, address))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AllowsUserAgent(IReadOnlyList<string> entries, string? userAgent)
        {
            if (entries.Count == 0)
            {
                return true;
            }

            if (userAgent is null)
            {
                return false;
            }

            return entries.Any(entry => string.Equals(entry, userAgent, StringComparison.OrdinalIgnoreCase));
        }
    }
}
