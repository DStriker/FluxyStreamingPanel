using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Rows;

namespace Fluxy.Core.Subscriptions.Repositories
{
    /// <summary>
    /// Reads and writes the subscriptions and their bouquet junction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The repository owns the query shape - the page with its three filters and two orders, the
    /// detail, the uniqueness probes and the replacement of the bouquet set - while the service
    /// owns the rules that decide whether a request may reach a write at all.
    /// </para>
    /// <para>
    /// The computed status is <b>projected here</b> rather than stored, and the status filter is
    /// translated into the same predicate before the count: a tag drawn from one rule and a
    /// filter built from another would be two answers to one question, and the day they
    /// disagreed the table would show rows the pager did not count.
    /// </para>
    /// </remarks>
    public interface ISubscriptionRepository
    {
        /// <summary>Reads one filtered page of the table, counted before paging.</summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many subscriptions one page holds.</param>
        /// <param name="search">Substring of the playlist id or either MAC, or null.</param>
        /// <param name="ownerId">Owner to keep, or null for every owner.</param>
        /// <param name="creatorId">Issuer to keep, or null for every issuer.</param>
        /// <param name="status">Computed state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionPage> GetPageAsync(
            int page,
            int pageSize,
            string? search,
            Guid? ownerId,
            Guid? creatorId,
            SubscriptionStatus? status,
            SubscriptionSortField sortBy,
            SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one subscription in full, with its bouquet list and plan-derived values.</summary>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves one subscription's public-access facts from whichever credential is named.
        /// </summary>
        /// <param name="playlistId">Exact stored playlist id, or null.</param>
        /// <param name="magMac">Exact stored canonical MAG MAC, or null.</param>
        /// <param name="playToken">Exact stored play token, or null.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionPublicAccessRow?> GetPublicAccessAsync(
            string? playlistId,
            string? magMac,
            string? playToken,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Pins the country/provider columns that are still null and returns the effective pins.
        /// </summary>
        /// <param name="subscriptionId">Identifier of the subscription.</param>
        /// <param name="countryCode">Country value to pin when the column is null, or null to leave it.</param>
        /// <param name="isp">Provider value to pin when the column is null, or null to leave it.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The update is conditional at the column level, so two concurrent first requests cannot
        /// overwrite each other's pinned value: the first writer wins and both reads return it.
        /// </remarks>
        Task<SubscriptionPins> SetPinsIfUnsetAsync(
            Guid subscriptionId,
            string? countryCode,
            string? isp,
            CancellationToken cancellationToken = default);

        /// <summary>Clears the named pin columns for a subscription.</summary>
        /// <param name="subscriptionId">Identifier of the subscription.</param>
        /// <param name="clearCountry">Whether to clear the country pin.</param>
        /// <param name="clearIsp">Whether to clear the provider pin.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task ClearPinsAsync(
            Guid subscriptionId,
            bool clearCountry,
            bool clearIsp,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one subscription for a change, with its bouquet links loaded and the row tracked.
        /// </summary>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<Subscription?> FindForUpdateAsync(
            Guid id,
            CancellationToken cancellationToken = default);

        /// <summary>Whether another subscription already holds the playlist id.</summary>
        /// <param name="playlistId">Identifier to probe, compared as stored.</param>
        /// <param name="exceptSubscription">Subscription to compare against itself, or null for a create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsPlaylistIdTakenAsync(
            string playlistId,
            Guid? exceptSubscription,
            CancellationToken cancellationToken = default);

        /// <summary>Whether a subscription already holds the playlist id at all.</summary>
        /// <param name="playlistId">Identifier to probe.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The generator's own probe, and separate from
        /// <see cref="IsPlaylistIdTakenAsync"/> only by the exclusion it does not need: a minted
        /// identifier belongs to no row yet, so there is no row to compare against itself.
        /// </remarks>
        Task<bool> PlaylistIdExistsAsync(
            string playlistId,
            CancellationToken cancellationToken = default);

        /// <summary>Whether another subscription already holds the MAG MAC.</summary>
        /// <param name="mac">Canonical <c>XX:XX:XX:XX:XX:XX</c>.</param>
        /// <param name="exceptSubscription">Subscription to compare against itself, or null for a create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsMagMacTakenAsync(
            string mac,
            Guid? exceptSubscription,
            CancellationToken cancellationToken = default);

        /// <summary>Whether another subscription already holds the Enigma2 MAC.</summary>
        /// <param name="mac">Canonical <c>XX:XX:XX:XX:XX:XX</c>.</param>
        /// <param name="exceptSubscription">Subscription to compare against itself, or null for a create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsEnigma2MacTakenAsync(
            string mac,
            Guid? exceptSubscription,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads an account as a subscription save needs it, or null when there is no such account.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionOwnerContext?> GetOwnerContextAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads a tariff plan as a subscription save needs it, or null when there is no such plan.
        /// </summary>
        /// <param name="planId">Identifier of the plan.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionPlanContext?> GetPlanContextAsync(
            Guid planId,
            CancellationToken cancellationToken = default);

        /// <summary>Every bouquet the installation has, in the bouquets' own order.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The default a create without a plan starts from: "all bouquets are preselected" is
        /// only expressible against the set that exists at that moment.
        /// </remarks>
        Task<IReadOnlyList<Guid>> GetAllBouquetIdsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>Reads which of the named bouquets exist.</summary>
        /// <param name="bouquetIds">Identifiers to test.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The subset of <paramref name="bouquetIds"/> that names a bouquet.</returns>
        Task<IReadOnlySet<Guid>> GetExistingBouquetIdsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Stages a new subscription and its bouquet set.</summary>
        /// <param name="subscription">Values the row is written with.</param>
        /// <param name="bouquetIds">Bouquets it carries while no plan is attached.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier the new row carries.</returns>
        Task<Guid> AddAsync(
            NewSubscription subscription,
            IReadOnlyList<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Stages a change to the stored fields of a subscription.</summary>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="subscription">Values the row must carry after the change.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>False when no row carries the identifier.</returns>
        Task<bool> UpdateAsync(
            Guid id,
            Subscription subscription,
            CancellationToken cancellationToken = default);

        /// <summary>Stages the removal of a subscription.</summary>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>False when no row carries the identifier.</returns>
        Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically replaces the subscription's single active play token in one UPDATE.
        /// </summary>
        /// <param name="subscriptionId">Identifier of the subscription.</param>
        /// <param name="token">New 64-character random token.</param>
        /// <param name="now">Timestamp written to <c>updated_at</c>.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>False when no row carries the identifier.</returns>
        /// <remarks>
        /// The statement is immediate (<c>ExecuteUpdate</c>) and last-wins: two concurrent
        /// rotations leave exactly the final token stored, and every earlier link fails at once.
        /// </remarks>
        Task<bool> SetPlayTokenAsync(
            Guid subscriptionId,
            string token,
            DateTimeOffset now,
            CancellationToken cancellationToken = default);

        /// <summary>Stages the replacement of the subscription's own bouquet set.</summary>
        /// <param name="subscriptionId">Identifier of the subscription.</param>
        /// <param name="bouquetIds">Every bouquet it must carry, empty to carry none.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task ReplaceBouquetsAsync(
            Guid subscriptionId,
            IReadOnlyList<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Counts the subscriptions attached to a tariff plan.</summary>
        /// <param name="planId">Identifier of the plan.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The probe behind the plan's own delete refusal: the foreign key is <c>RESTRICT</c>, so
        /// the database would refuse it anyway, and asking first answers with a code and a count
        /// instead of a provider error.
        /// </remarks>
        Task<int> CountForPlanAsync(Guid planId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Counts the distinct accounts whose subscription names each server as its preferred one.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// One row per <c>preferred_server_id</c> that is named, with no null group: a subscription
        /// that names no server is not a fact about any server. A server no subscription names is
        /// absent rather than present with zero.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>Distinct owners, not distinct subscriptions.</b> An account holding two subscriptions
        /// placed on one server is one viewer, which is what the dashboard's per-server figure
        /// means.
        /// </para>
        /// <para>
        /// One grouped query over the whole table, not a probe per server: the dashboard names
        /// every server it holds, and a count per row would be an N+1 over the servers.
        /// </para>
        /// </remarks>
        Task<IReadOnlyList<PreferredServerUserCountRow>> ReadPreferredServerUserCountsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the distinct owners of one reseller's own subscriptions, in a deterministic
        /// order.
        /// </summary>
        /// <param name="resellerId">Issuer whose subscriptions are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// One row per distinct owner, ordered by login name and then identifier so a page turn
        /// of the filter list is repeatable. A reseller whose subscriptions have no owner never
        /// happens - every subscription has one - but an empty table answers an empty list
        /// rather than null.
        /// </returns>
        /// <remarks>
        /// The filter's options are the owners of the caller's own rows and nothing else: an
        /// owner it has never issued to must not appear, or the filter would offer a value that
        /// always answers an empty page. The reseller id is the only predicate, so the read
        /// cannot widen past the caller even if a future caller passed somebody else's id.
        /// </remarks>
        Task<IReadOnlyList<SubscriptionOwnerRow>> ReadOwnersAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default);
    }
}
