using Fluxy.Core.Portal.Enums;

namespace Fluxy.Core.Portal.Repositories
{
    /// <summary>
    /// Per-MAC portal favorites persistence.
    /// </summary>
    /// <remarks>
    /// Writes are immediate atomic SQL statements (idempotent inserts/conflict-safe replace), so
    /// concurrent requests for the same MAC cannot fail with a unique violation; the caller's
    /// single unit-of-work save is a harmless no-op over these methods.
    /// </remarks>
    public interface IPortalFavoritesRepository
    {
        /// <summary>Lists favorited content ids for one MAC and content kind.</summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="kind">Content family.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<Guid>> ListIdsAsync(
            string mac,
            PortalFavoriteKind kind,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Replaces one MAC's favorites of one kind with exactly the given ids, serialized per
        /// (mac, kind) and conflict-safe under concurrency.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="kind">Content family.</param>
        /// <param name="contentIds">Replacement set.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task ReplaceKindAsync(
            string mac,
            PortalFavoriteKind kind,
            IReadOnlyCollection<Guid> contentIds,
            CancellationToken cancellationToken = default);

        /// <summary>Adds one favorite idempotently when it is not already present.</summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="kind">Content family.</param>
        /// <param name="contentId">Content identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task AddAsync(
            string mac,
            PortalFavoriteKind kind,
            Guid contentId,
            CancellationToken cancellationToken = default);

        /// <summary>Removes one favorite when present (idempotent).</summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="kind">Content family.</param>
        /// <param name="contentId">Content identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task RemoveAsync(
            string mac,
            PortalFavoriteKind kind,
            Guid contentId,
            CancellationToken cancellationToken = default);
    }
}
