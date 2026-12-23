using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Outcomes;
using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Reads and edits a client's own subscriptions.
    /// </summary>
    /// <remarks>
    /// Every read and write is narrowed to <c>subscriptions.user_id = subject</c>; no query value
    /// can widen or redirect it. A foreign row and a missing row answer the same null/not-found.
    /// </remarks>
    public interface IClientSubscriptionService
    {
        /// <summary>Reads one filtered page of the caller's own subscriptions.</summary>
        /// <param name="subject">Owner the rows are forced to.</param>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many subscriptions one page holds.</param>
        /// <param name="search">Substring of the playlist id or either MAC, or null.</param>
        /// <param name="status">Computed state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionPage> GetPageAsync(
            Guid subject,
            int page,
            int pageSize,
            string? search,
            SubscriptionStatus? status,
            SubscriptionSortField sortBy,
            SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one of the caller's own subscriptions in full.</summary>
        /// <param name="subject">Owner the row must belong to.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The detail and its identifier-editing capability for an owned row, or null for a row
        /// that does not exist and for one that belongs to another account - the two are
        /// deliberately indistinguishable.
        /// </returns>
        Task<ClientSubscriptionDetail?> GetAsync(
            Guid subject,
            Guid id,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Replaces existing service identifiers and/or edits the two allowlists, the preferred
        /// server and the provider lock on one of the caller's own subscriptions.
        /// </summary>
        /// <param name="subject">Owner the row must belong to.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="patch">The eight allowed fields; null/absent means keep.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The outcome describing the write, a refusal, or a conflict.</returns>
        Task<ClientSubscriptionEditOutcome> UpdateAsync(
            Guid subject,
            Guid id,
            ClientSubscriptionPatch patch,
            CancellationToken cancellationToken = default);

        /// <summary>Mints a playlist id no subscription holds yet, without writing anything.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>A fresh 32-character lower-case hexadecimal identifier.</returns>
        Task<string> GeneratePlaylistIdAsync(CancellationToken cancellationToken = default);
    }
}
