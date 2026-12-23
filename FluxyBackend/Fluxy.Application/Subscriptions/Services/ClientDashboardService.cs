using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Builds the client dashboard: the caller's usable and total subscription figures, the
    /// live connection count, the nearest expiry and the two short preview lists.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every read is scoped to the caller's own account.</b> The subscription reads force
    /// <c>ownerId = subject</c> and pass no issuer, and the connection reads are keyed on
    /// <c>subscriptions.user_id</c> - never on <c>reseller_id</c> or any query value.
    /// </para>
    /// <para>
    /// <b>Usable means not expired and not blocked, which includes trials.</b> The composed
    /// status filters <see cref="SubscriptionStatus.Active"/> and
    /// <see cref="SubscriptionStatus.Trial"/> are read as two pages and merged in the service,
    /// so the count and the preview describe the same predicate and a trial is never dropped
    /// the way a single "active only" filter would drop it.
    /// </para>
    /// <para>
    /// <b>There is no server-side cache.</b> A shared key would hand one account another's
    /// figures; the snapshot is assembled per request and the transport marks it no-store.
    /// </para>
    /// </remarks>
    public sealed class ClientDashboardService : IClientDashboardService
    {
        private readonly IConnectionLogRepository _connectionLogs;
        private readonly ISubscriptionRepository _subscriptions;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientDashboardService"/> class.
        /// </summary>
        /// <param name="connectionLogs">Repository the live count and recent connections are read from.</param>
        /// <param name="subscriptions">Repository the caller's subscriptions are read from.</param>
        /// <param name="time">Clock the snapshot's generation instant is taken from.</param>
        public ClientDashboardService(
            IConnectionLogRepository connectionLogs,
            ISubscriptionRepository subscriptions,
            TimeProvider time)
        {
            _connectionLogs = connectionLogs;
            _subscriptions = subscriptions;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<ClientDashboardSnapshot> GetAsync(
            Guid subject,
            CancellationToken cancellationToken = default)
        {
            var now = _time.GetUtcNow();

            var total = await _subscriptions.GetPageAsync(
                page: 1,
                pageSize: 1,
                search: null,
                ownerId: subject,
                creatorId: null,
                status: null,
                sortBy: SubscriptionSortField.CreatedAt,
                sortOrder: SubscriptionSortOrder.Descending,
                cancellationToken);

            var active = await _subscriptions.GetPageAsync(
                page: 1,
                pageSize: ClientDashboardLimits.SubscriptionPageSize,
                search: null,
                ownerId: subject,
                creatorId: null,
                status: SubscriptionStatus.Active,
                sortBy: SubscriptionSortField.ExpireAt,
                sortOrder: SubscriptionSortOrder.Ascending,
                cancellationToken);

            var trial = await _subscriptions.GetPageAsync(
                page: 1,
                pageSize: ClientDashboardLimits.SubscriptionPageSize,
                search: null,
                ownerId: subject,
                creatorId: null,
                status: SubscriptionStatus.Trial,
                sortBy: SubscriptionSortField.ExpireAt,
                sortOrder: SubscriptionSortOrder.Ascending,
                cancellationToken);

            var connections = await _connectionLogs.CountLiveForOwnerAsync(
                subject,
                cancellationToken);

            var recent = await _connectionLogs.ReadRecentForOwnerAsync(
                subject,
                ClientDashboardLimits.RecentConnectionLimit,
                cancellationToken);

            // Both pages are already ordered soonest first with the never-expiring rows last;
            // the merge repeats that order across the two states and cuts the preview. The first
            // row's expiry is the nearest expiry among usable subscriptions.
            var usable = active.Items
                .Concat(trial.Items)
                .Where(item => ClientSubscriptionRules.IsUsable(item.Status))
                .OrderBy(item => item.ExpireAt is null)
                .ThenBy(item => item.ExpireAt)
                .ThenBy(item => item.CreatedAt)
                .ThenBy(item => item.Id)
                .ToList();

            var preview = usable
                .Take(ClientDashboardLimits.SubscriptionPageSize)
                .Select(item => new ClientDashboardSubscriptionItem
                {
                    Id = item.Id,
                    TariffPlanName = item.TariffPlanName,
                    ExpireAt = item.ExpireAt,
                    Status = item.Status,
                    ActiveConnectionCount = item.ActiveConnectionCount,
                    MaxConnections = item.MaxConnections,
                    Services = ClientSubscriptionRules.PresentServices(
                        item.PlaylistId,
                        item.MagMac,
                        item.Enigma2Mac)
                })
                .ToList();

            return new ClientDashboardSnapshot
            {
                GeneratedAt = now,
                UsableSubscriptions = active.Total + trial.Total,
                ActiveConnections = connections,
                TotalSubscriptions = total.Total,
                NearestExpiryAt = usable.Count == 0 ? null : usable[0].ExpireAt,
                Subscriptions = preview,
                RecentConnections = recent
            };
        }
    }
}
