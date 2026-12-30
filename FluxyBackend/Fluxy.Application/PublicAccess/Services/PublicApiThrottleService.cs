using System.Net;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Utils;
using Fluxy.Core.Settings.Interfaces;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// Applies the settings-driven flood limit and whitelist to one public-API request.
    /// </summary>
    /// <remarks>
    /// A zero limit or a whitelisted client skips the window store entirely. A store failure is
    /// fail-closed: the caller answers a neutral 404 with the <c>rate_limited</c> reason without
    /// revealing which identifier was named. Exceeding the limit ensures the twenty-four-hour
    /// ban and returns <see cref="PublicApiThrottleAction.RateLimited"/>.
    /// </remarks>
    public sealed class PublicApiThrottleService : IPublicApiThrottleService
    {
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IPublicApiWindowStore _windows;
        private readonly IPublicApiBanService _bans;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiThrottleService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiThrottleService"/> class.
        /// </summary>
        /// <param name="settings">Settings snapshot supplying limit and whitelist.</param>
        /// <param name="windows">Sliding-window store.</param>
        /// <param name="bans">Service that ensures the twenty-four-hour ban.</param>
        /// <param name="time">Clock the window timestamps come from.</param>
        /// <param name="logger">Logger store and ban failures are reported to.</param>
        public PublicApiThrottleService(
            ISettingsSnapshotProvider settings,
            IPublicApiWindowStore windows,
            IPublicApiBanService bans,
            TimeProvider time,
            ILogger<PublicApiThrottleService> logger)
        {
            _settings = settings;
            _windows = windows;
            _bans = bans;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<PublicApiThrottleAction> ObserveAsync(
            string clientAddress,
            bool openWindow,
            CancellationToken cancellationToken = default)
        {
            var settings = _settings.ApplicationSnapshot;
            var limit = settings.PublicApiFloodLimit;

            if (limit <= 0)
            {
                return PublicApiThrottleAction.Allowed;
            }

            if (IsWhitelisted(clientAddress, settings.PublicApiFloodWhitelist))
            {
                return PublicApiThrottleAction.Allowed;
            }

            var observation = await _windows.ObserveAsync(
                clientAddress,
                openWindow,
                limit,
                _time.GetUtcNow(),
                cancellationToken);

            if (!observation.Available)
            {
                PublicApiMetrics.ThrottleStoreFailures.Add(1);

                if (openWindow)
                {
                    // An invalid/incomplete request would write to the window: fail closed with a
                    // neutral rate-limited refusal rather than letting enumeration through.
                    _logger.LogWarning(
                        "The public-API throttle window store was unavailable for {ClientAddress} " +
                        "while a suspicious window was being opened; failing closed.",
                        clientAddress);

                    return PublicApiThrottleAction.StoreUnavailable;
                }

                // A request that does not open a window performs no throttle write; an
                // unavailable store degrades to fail-open so valid public traffic (for example
                // the guide endpoint in a redisless deployment) keeps being served.
                _logger.LogWarning(
                    "The public-API throttle window store was unavailable for {ClientAddress}; " +
                    "the request performs no throttle write and is allowed to continue.",
                    clientAddress);

                return PublicApiThrottleAction.Allowed;
            }

            if (!observation.Exceeded)
            {
                return PublicApiThrottleAction.Allowed;
            }

            try
            {
                await _bans.EnsureBanAsync(clientAddress, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // The refusal is still the rate limit; the ban write failure is observable for
                // the next reconciliation/sweep and never turns the refusal into an oracle.
                _logger.LogError(
                    exception,
                    "The automatic public-API ban for {ClientAddress} could not be stored.",
                    clientAddress);
                PublicApiMetrics.BanFailures.Add(1);
            }

            return PublicApiThrottleAction.RateLimited;
        }

        private static bool IsWhitelisted(string clientAddress, IEnumerable<string> entries)
        {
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
    }
}
