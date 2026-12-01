using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Utils;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Repositories;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Builds the reseller dashboard: the balance, the live and issued figures, and the two short
    /// lists beneath them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Four reads, run one after another.</b> They are four statements on one scoped context,
    /// and a context is not safe for concurrent commands, so they are awaited in turn rather than
    /// gathered - the same shape <c>DashboardService</c> uses.
    /// </para>
    /// <para>
    /// <b>The account row is the gate.</b> An account that does not exist, or whose effective
    /// status is not <see cref="UserStatus.Registered"/>, answers null; the transport turns that
    /// into <c>account_not_active</c>. Nothing is read on behalf of an account that could not sign
    /// in.
    /// </para>
    /// <para>
    /// <b>Both lists are previews.</b> Each is cut at the limit in
    /// <see cref="ResellerDashboardLimits"/> and delegates the filtering and the ordering to the
    /// repositories, so the same predicate that answers the count also answers the rows.
    /// </para>
    /// </remarks>
    public sealed class ResellerDashboardService : IResellerDashboardService
    {
        private readonly IConnectionLogRepository _connectionLogs;
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IUserLogRepository _userLogs;
        private readonly IUserRepository _users;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerDashboardService"/> class.
        /// </summary>
        /// <param name="connectionLogs">Repository the live connection counts are read from.</param>
        /// <param name="subscriptions">Repository the active subscriptions are read from.</param>
        /// <param name="userLogs">Repository the activity list is read from.</param>
        /// <param name="users">Repository the balance and the account's state are read from.</param>
        /// <param name="time">Clock the snapshot's generation instant is taken from.</param>
        public ResellerDashboardService(
            IConnectionLogRepository connectionLogs,
            ISubscriptionRepository subscriptions,
            IUserLogRepository userLogs,
            IUserRepository users,
            TimeProvider time)
        {
            _connectionLogs = connectionLogs;
            _subscriptions = subscriptions;
            _userLogs = userLogs;
            _users = users;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<ResellerDashboardSnapshot?> GetAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default)
        {
            var connections = await _connectionLogs.CountLiveForResellerAsync(
                resellerId,
                cancellationToken);

            var subscriptions = await _subscriptions.GetPageAsync(
                page: 1,
                pageSize: ResellerDashboardLimits.SubscriptionPageSize,
                search: null,
                ownerId: null,
                creatorId: resellerId,
                status: SubscriptionStatus.Active,
                sortBy: SubscriptionSortField.ExpireAt,
                sortOrder: SubscriptionSortOrder.Ascending,
                cancellationToken);

            // The account row answers the balance and whether the account may be shown at all.
            // Read after the two aggregates so the gate is the last thing before the answer - an
            // inactive account must not reach the transport as a snapshot.
            var profile = await _users.GetProfileAsync(resellerId, cancellationToken);

            if (profile is null || profile.Status is not UserStatus.Registered)
            {
                return null;
            }

            var activity = await _userLogs.GetPageAsync(
                page: 1,
                pageSize: ResellerDashboardLimits.ActivityPageSize,
                search: null,
                userIds: [resellerId],
                groupIds: null,
                recordTypes: null,
                ip: null,
                countryCode: null,
                isp: null,
                dateFrom: null,
                dateTo: null,
                sortBy: UserLogSortField.CreatedAt,
                sortOrder: UserLogSortOrder.Descending,
                cancellationToken);

            return new ResellerDashboardSnapshot
            {
                GeneratedAt = _time.GetUtcNow(),
                Credits = profile.Credits,
                ActiveConnections = connections.ConnectionCount,
                UsersWithActiveConnections = connections.UserCount,
                ActiveSubscriptions = subscriptions.Total,
                Activity = activity.Items
                    .Select(item => new ResellerDashboardActivityItem
                    {
                        Id = item.Id,
                        RecordType = item.RecordType,
                        IsSuccess = item.IsSuccess,
                        Description = item.Description,
                        CreatedAt = item.CreatedAt
                    })
                    .ToList(),
                Subscriptions = subscriptions.Items
                    .Select(item => new ResellerDashboardSubscriptionItem
                    {
                        Id = item.Id,
                        OwnerUsername = item.Username,
                        ExpireAt = item.ExpireAt,
                        Status = item.Status,
                        ActiveConnectionCount = item.ActiveConnectionCount,
                        MaxConnections = item.MaxConnections
                    })
                    .ToList()
            };
        }
    }
}
