using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Opens and completes live connection log rows for the relay engine.
    /// </summary>
    /// <remarks>
    /// The open is serialized per subscription by a row lock inside one transaction: count the
    /// live rows, refuse a finite ceiling at <c>current &gt;= max</c>, insert the row with the
    /// main-server id and network snapshot, and register the in-process relay token before the
    /// commit. Only after the commit may bytes be relayed. Completion unregisters and stamps
    /// <c>ended_at</c> idempotently with its own cleanup path, so a client abort still closes
    /// the row.
    /// </remarks>
    public sealed class RelayConnectionService : IRelayConnectionService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IConnectionLogRepository _logs;
        private readonly IActiveRelayRegistry _registry;
        private readonly IGeoIpResolver _geoIp;
        private readonly TimeProvider _time;
        private readonly ILogger<RelayConnectionService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="RelayConnectionService"/> class.
        /// </summary>
        public RelayConnectionService(
            IUnitOfWork unitOfWork,
            IConnectionLogRepository logs,
            IActiveRelayRegistry registry,
            IGeoIpResolver geoIp,
            TimeProvider time,
            ILogger<RelayConnectionService> logger)
        {
            _unitOfWork = unitOfWork;
            _logs = logs;
            _registry = registry;
            _geoIp = geoIp;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<RelayConnectionAttempt> TryOpenAsync(
            RelayConnectionRequest request,
            CancellationToken cancellationToken = default)
        {
            var ip = NormalizeIp(request.Ip);
            var userAgent = NormalizeUserAgent(request.UserAgent);
            var (countryCode, isp) = await ResolveGeoAsync(ip, cancellationToken);
            var now = _time.GetUtcNow();
            Guid? openedId = null;

            try
            {
                return await _unitOfWork.ExecuteInTransactionAsync(
                    async token =>
                    {
                        await _logs.LockSubscriptionForUpdateAsync(request.SubscriptionId, token);

                        var current = await _logs.CountLiveForSubscriptionAsync(
                            request.SubscriptionId,
                            token);

                        if (request.MaxConnections is { } max && current >= max)
                        {
                            return RelayConnectionAttempt.LimitReached();
                        }

                        var connectionId = await _logs.AddAsync(
                            new NewConnectionLog
                            {
                                SubscriptionId = request.SubscriptionId,
                                StreamKind = request.StreamKind,
                                StreamId = request.StreamId,
                                ServerId = MainServer.Id,
                                Ip = ip,
                                UserAgent = userAgent,
                                CountryCode = countryCode,
                                Isp = isp,
                                StartedAt = now,
                                EndedAt = null,
                                BroadcastPid = request.BroadcastPid
                            },
                            token);

                        if (!_registry.TryRegister(
                            connectionId,
                            request.SubscriptionId,
                            request.StreamId,
                            request.StreamKind,
                            out _))
                        {
                            throw new InvalidOperationException(
                                "The relay connection identifier is already registered.");
                        }

                        openedId = connectionId;

                        await _unitOfWork.SaveChangesAsync(token);

                        return RelayConnectionAttempt.Open(connectionId);
                    },
                    cancellationToken);
            }
            catch
            {
                if (openedId is { } id)
                {
                    _registry.Unregister(id);
                }

                throw;
            }
        }

        /// <inheritdoc />
        public async Task CompleteAsync(
            Guid connectionId,
            CancellationToken cancellationToken = default)
        {
            _ = cancellationToken;

            _registry.Unregister(connectionId);

            try
            {
                // Independent cleanup: the request token may already be aborted, and the row must
                // still be stamped closed. A failure is logged and never turns a finished stream
                // or a client abort into a second status.
                await _logs.EndConnectionAsync(
                    connectionId,
                    _time.GetUtcNow(),
                    CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Connection log row {ConnectionId} could not be ended during cleanup ({ErrorType}).",
                    connectionId,
                    exception.GetType().Name);
            }
        }

        private async Task<(string? CountryCode, string? Isp)> ResolveGeoAsync(
            string address,
            CancellationToken cancellationToken)
        {
            try
            {
                var geo = await _geoIp.ResolveAsync(address, cancellationToken);

                if (geo.IsUnknown)
                {
                    return (null, null);
                }

                var country = LoginGuardPolicy.NormalizeCountry(geo.CountryCode);
                var isp = Cut(geo.Organization, ConnectionLogListLimits.IspMaxLength);

                return (country, isp);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "GeoIP could not be resolved while opening a relay connection; the row carries no network fields ({ErrorType}).",
                    exception.GetType().Name);
                return (null, null);
            }
        }

        private static string NormalizeIp(string? address)
        {
            var trimmed = address?.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                return PublicApiClientAddress.UnknownClient;
            }

            return trimmed.Length <= ConnectionLogListLimits.IpMaxLength
                ? trimmed
                : trimmed[..ConnectionLogListLimits.IpMaxLength];
        }

        private static string? NormalizeUserAgent(string? userAgent)
        {
            var trimmed = userAgent?.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                return null;
            }

            return trimmed.Length <= ConnectionLogListLimits.UserAgentMaxLength
                ? trimmed
                : trimmed[..ConnectionLogListLimits.UserAgentMaxLength];
        }

        private static string? Cut(string? value, int maxLength)
        {
            var trimmed = value?.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                return null;
            }

            return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
        }
    }
}
