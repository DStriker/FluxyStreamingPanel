using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Outcomes;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Rows;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Reads and changes the subscriptions one reseller issued, spending that reseller's own
    /// credits where a plan charges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A second service rather than extra methods on <see cref="ISubscriptionService"/>: every
    /// operation here is narrowed to one caller's rows and priced against that caller's balance,
    /// and the admin service answers the installation-wide list and has no balance to spend. The
    /// two would disagree about ownership on every call, so the reseller surface owns its own
    /// path to a row - <c>RequireOwnedAsync</c> - and no verb can forget the narrowing.
    /// </para>
    /// <para>
    /// The set of operations is the reseller-settable subset of the admin one: list, detail,
    /// owners, lookup, create, patch, prolong and the playlist generator. There is no delete, no
    /// owner transfer and no plan change - those have no member of the command types, which is
    /// the fence rather than a hidden button.
    /// </para>
    /// </remarks>
    public interface IResellerSubscriptionService
    {
        /// <summary>Reads one page of the caller's own subscriptions, counted before paging.</summary>
        /// <param name="resellerId">Issuer whose rows are read - the token's subject.</param>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many subscriptions one page holds.</param>
        /// <param name="search">Substring of the playlist id, MAG MAC or Enigma2 MAC, or null.</param>
        /// <param name="ownerId">Owner to keep, or null for every owner of the caller's rows.</param>
        /// <param name="status">Computed state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionPage> GetPageAsync(
            Guid resellerId,
            int page,
            int pageSize,
            string? search,
            Guid? ownerId,
            Enums.SubscriptionStatus? status,
            Enums.SubscriptionSortField sortBy,
            Enums.SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one of the caller's subscriptions in full, or answers not found.
        /// </summary>
        /// <param name="resellerId">Issuer the row must belong to - the token's subject.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The detail when the row belongs to the caller, or null for a row that does not exist
        /// <b>and</b> for one that belongs to another reseller - the two are indistinguishable,
        /// which is what keeps the endpoint from being an oracle for another's rows.
        /// </returns>
        Task<SubscriptionDetail?> GetAsync(
            Guid resellerId,
            Guid id,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the distinct owners of the caller's own subscriptions.</summary>
        /// <param name="resellerId">Issuer whose rows are read - the token's subject.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<SubscriptionOwnerRow>> GetOwnersAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves a typed username as a possible owner: the caller itself or a <c>Client</c>.
        /// </summary>
        /// <param name="resellerId">Issuer asking - the token's subject.</param>
        /// <param name="username">Login name the form typed.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The authoritative check is repeated on create; this only drives the form's found /
        /// not-found state, and a miss is identical for every reason a name does not resolve.
        /// </remarks>
        Task<OwnerResolution> LookupOwnerAsync(
            Guid resellerId,
            string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves the group whose plans a reseller read should answer, from an optional owner.
        /// </summary>
        /// <param name="resellerId">Issuer asking - the token's subject.</param>
        /// <param name="ownerId">Owner the read names, or null for the caller itself.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<ResellerOwnerScope> ResolveOwnerScopeAsync(
            Guid resellerId,
            Guid? ownerId,
            CancellationToken cancellationToken = default);

        /// <summary>Issues a subscription under a mandatory plan, charging its cost.</summary>
        /// <param name="resellerId">Issuer - the token's subject; stamped, never named.</param>
        /// <param name="input">Everything the form supplied.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The outcome: created with a cost, or the refusal that stopped it.</returns>
        Task<ResellerSubscriptionOutcome> CreateAsync(
            Guid resellerId,
            NewResellerSubscription input,
            CancellationToken cancellationToken = default);

        /// <summary>Changes the fields a plan does not own.</summary>
        /// <param name="resellerId">Issuer the row must belong to - the token's subject.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="patch">What to change about it.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<ResellerSubscriptionOutcome> UpdateAsync(
            Guid resellerId,
            Guid id,
            ResellerSubscriptionPatch patch,
            CancellationToken cancellationToken = default);

        /// <summary>Extends the row's period from its end, charging the plan's cost again.</summary>
        /// <param name="resellerId">Issuer the row must belong to - the token's subject.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<ResellerSubscriptionOutcome> ProlongAsync(
            Guid resellerId,
            Guid id,
            CancellationToken cancellationToken = default);

        /// <summary>Mints a playlist id no subscription holds yet, without writing anything.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<string> GeneratePlaylistIdAsync(CancellationToken cancellationToken = default);
    }
}
