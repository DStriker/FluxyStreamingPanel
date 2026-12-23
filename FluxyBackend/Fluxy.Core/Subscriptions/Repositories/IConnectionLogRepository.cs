using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Rows;

namespace Fluxy.Core.Subscriptions.Repositories
{
    /// <summary>
    /// Reads the streaming connection log and wipes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Read, count, insert for the trial seeder, and clear.</b> Nothing in this pass captures
    /// a connection: the process that relays the stream will own the write path, and it is not
    /// this endpoint. The one insert intent here exists for the Development trial seeder, whose
    /// rows must point at real subscriptions and streams - the foreign key is there to prevent a
    /// fabricated identifier, so the seeder cannot plant rows through raw SQL the way a test
    /// fixture can. It is storage plumbing, not capture logic: it applies no rule about which
    /// allowance was spent or which moment a row opens, and no production endpoint reaches it.
    /// </para>
    /// <para>
    /// <b>The dashboard adds grouped reads.</b> <see cref="ReadLiveServerCountsAsync"/> and
    /// <see cref="CountLiveUsersAsync"/> answer the installation and per-server figures the admin
    /// dashboard draws, and <see cref="CountLiveForResellerAsync"/> answers the reseller one; each
    /// is one grouped query and none leaves this layer.
    /// </para>
    /// <para>
    /// The repository owns the query shape: the predicate every filter contributes, the count
    /// taken under that same predicate, the order with its tie-break, and the extra read that
    /// resolves the stream titles of one page. The service owns nothing but the delegation today;
    /// the transport owns which parameter becomes which answer.
    /// </para>
    /// </remarks>
    public interface IConnectionLogRepository
    {
        /// <summary>
        /// Reads one filtered page of the log, counted before paging.
        /// </summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many connections one page holds.</param>
        /// <param name="search">Case-insensitive substring of the address, user agent or provider, or null.</param>
        /// <param name="streamKind">Medium to keep - the caller always names exactly one.</param>
        /// <param name="liveOnly">True to keep only the sessions that have not ended.</param>
        /// <param name="subscriptionId">Subscription to keep, or null for every subscription.</param>
        /// <param name="ownerId">Owner of the subscription to keep, or null for every owner.</param>
        /// <param name="streamId">Opaque stream identifier to keep, or null for every stream.</param>
        /// <param name="serverId">Server to keep, or null for every server including unattributed rows.</param>
        /// <param name="ip">Address to keep, compared exactly, or null.</param>
        /// <param name="countryCode">Upper-case ISO alpha-2 country to keep, or null.</param>
        /// <param name="isp">Provider to keep, compared exactly, or null.</param>
        /// <param name="userAgent">User agent to keep, compared exactly, or null.</param>
        /// <param name="startedFrom">Earliest <c>started_at</c> to keep, inclusive, or null.</param>
        /// <param name="startedTo">Latest <c>started_at</c> to keep, inclusive, or null.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <param name="resellerId">
        /// Reseller whose subscriptions the connections are read under, or null for every
        /// reseller. Translated into a <c>subscriptions.reseller_id</c> existence predicate, so
        /// <c>total</c> is counted under it exactly as every other filter is. Appended last so
        /// every existing call site compiles unchanged.
        /// </param>
        Task<ConnectionLogPage> GetPageAsync(
            int page,
            int pageSize,
            string? search,
            ConnectionStreamKind streamKind,
            bool liveOnly,
            Guid? subscriptionId,
            Guid? ownerId,
            Guid? streamId,
            Guid? serverId,
            string? ip,
            string? countryCode,
            string? isp,
            string? userAgent,
            DateTimeOffset? startedFrom,
            DateTimeOffset? startedTo,
            ConnectionLogSortField sortBy,
            ConnectionLogSortOrder sortOrder,
            CancellationToken cancellationToken = default,
            Guid? resellerId = null);

        /// <summary>
        /// Deletes every row of the log and reports how many were removed.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// <b>The whole table, whatever the screen was filtered to.</b> The button says "clear all
        /// logs", and a delete that obeyed a filter the caller happened not to send would wipe a
        /// different set from the one it named. Both media, live and finished alike.
        /// </para>
        /// <para>
        /// <b><c>ExecuteDelete</c> is immediate and outside the unit of work</b>, so there is no
        /// save for the service to call and no transaction to roll back: the statement either ran
        /// or it did not. That is the same trade the token stores make, and it is acceptable here
        /// because the operation is a single statement whose only outcome is "the table is empty".
        /// An empty table is success with a count of zero, not a refusal - the second press of a
        /// button that already did its job must not read as an error.
        /// </para>
        /// </remarks>
        /// <returns>How many rows were deleted; zero when the table was already empty.</returns>
        Task<int> ClearAllAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages new connection rows, left for the caller's single save.
        /// </summary>
        /// <param name="logs">Rows to stage, in the order they are given.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// <b>Its only caller is the Development trial seeder.</b> It exists because the rows a
        /// screen is demonstrated with must name real subscriptions and streams - the foreign key
        /// on <c>subscription_id</c> refuses a fabricated identifier, and the title the page draws
        /// is resolved from a real stream row - and a seeder in the application layer may not
        /// reach an internal persistence type to write one.
        /// </para>
        /// <para>
        /// <b>It is storage plumbing, not capture.</b> No rule lives here about which allowance
        /// was spent, which session opened the connection or which moment it ended; those belong
        /// to the relaying process, whose write path arrives with it. There is no production
        /// endpoint behind this method, and a request cannot reach it.
        /// </para>
        /// </remarks>
        /// <returns>The number of rows staged. The caller commits them.</returns>
        Task<int> AddRangeAsync(
            IReadOnlyList<NewConnectionLog> logs,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts every row of the log.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The seeder's idempotence probe: a table that already holds anything is a table the
        /// operator has used, and inserting trial rows over it would mix invented evidence into
        /// a real log.
        /// </remarks>
        Task<int> CountAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts the live connections of every server, grouped by the server that served them.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// One row per <c>server_id</c> that has a live connection - plus the unattributed group,
        /// whose <see cref="ConnectionLogServerCountRow.ServerId"/> is null. A server with no live
        /// connections is absent from the answer rather than present with zero.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>One grouped query, not a count per row.</b> The dashboard asks about every server the
        /// installation holds; a correlated subquery in its projection would be an N+1 over the
        /// servers, and a join over the log would multiply the group by its own rows. Grouping in
        /// the database is the same shape <c>SubscriptionRepository</c>'s
        /// <c>ReadActiveConnectionCountsAsync</c> uses for one page.
        /// </para>
        /// <para>
        /// <b>The null group is kept.</b> A connection whose capture path could not name a server
        /// still happened; it counts in the installation total and contributes to no server row.
        /// Dropping the group here would make the installation total disagree with the log.
        /// </para>
        /// </remarks>
        Task<IReadOnlyList<ConnectionLogServerCountRow>> ReadLiveServerCountsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts the live connections of one reseller's subscriptions, and the distinct accounts
        /// that own them.
        /// </summary>
        /// <param name="resellerId">Identifier of the reseller whose subscriptions are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// One row holding both figures; an empty set answers zeroes rather than null.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>Live is <c>ended_at IS NULL</c> and nothing else</b>, the same predicate every other
        /// count in this interface is built on. The rows are joined to <c>subscriptions</c> by
        /// <c>subscription_id</c> and kept where <c>reseller_id</c> names the caller:
        /// <see cref="ResellerConnectionCountRow.ConnectionCount"/> counts the log rows and
        /// <see cref="ResellerConnectionCountRow.UserCount"/> counts the distinct
        /// <c>subscriptions.user_id</c> behind them.
        /// </para>
        /// <para>
        /// <b>One grouped read, never an N+1 over the subscriptions.</b> A reseller may hold many
        /// subscriptions, and a count per row would be one round trip each for two integers; the
        /// whole answer is a single statement.
        /// </para>
        /// <para>
        /// An empty set is success with zeroes, not null: a reseller whose subscriptions have no
        /// live connection still has a dashboard to draw.
        /// </para>
        /// </remarks>
        Task<ResellerConnectionCountRow> CountLiveForResellerAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts the distinct accounts with at least one live connection, across every server.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>Distinct owners, not distinct connections.</b> One viewer watching two streams is one
        /// user, which is why the dashboard's installation figure is not the sum of the per-server
        /// user counts: a viewer whose connections land on two servers is one person in this answer
        /// and two rows in the grouped one. The unattributed rows count here, because they are real
        /// connections by a real account.
        /// </remarks>
        Task<int> CountLiveUsersAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts the live connections made under one account's own subscriptions, across both
        /// media.
        /// </summary>
        /// <param name="ownerId">Owner whose subscriptions the connections are read under.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The number of rows whose <c>ended_at</c> is null.</returns>
        /// <remarks>
        /// <b>Scoped by <c>subscriptions.user_id</c>, never by issuer.</b> This is the client
        /// dashboard's figure: the connections are the caller's own subscriptions' connections,
        /// with no medium filter and no dependency on who issued the row. One count query, so
        /// the answer is bounded by the caller's rows rather than by an N+1 over them.
        /// </remarks>
        Task<int> CountLiveForOwnerAsync(
            Guid ownerId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the newest connections made under one account's own subscriptions, across both
        /// media, with the stream titles resolved.
        /// </summary>
        /// <param name="ownerId">Owner whose subscriptions the connections are read under.</param>
        /// <param name="limit">Most rows to answer.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// Up to <paramref name="limit"/> rows, newest start first, with a null title where the
        /// stream row no longer exists. An empty list when the account has no connections.
        /// </returns>
        /// <remarks>
        /// One page query over both media plus one keyed title read per medium the page names,
        /// never one lookup per row. The owner predicate is an existence check on the
        /// subscription, the same shape the owner filter of the paged log read uses.
        /// </remarks>
        Task<IReadOnlyList<ClientRecentConnectionItem>> ReadRecentForOwnerAsync(
            Guid ownerId,
            int limit,
            CancellationToken cancellationToken = default);
    }
}
