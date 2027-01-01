using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Repositories;
using Fluxy.DataAccess.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IPortalFavoritesRepository"/>.
    /// </summary>
    /// <remarks>
    /// Writes are immediate atomic SQL statements: an add is an idempotent
    /// <c>INSERT ... ON CONFLICT (mac, content_kind, content_id) DO NOTHING</c>, a remove is a
    /// plain delete, and a replace is serialized per (mac, kind) with a transaction-scoped advisory
    /// lock around delete + conflict-safe inserts so concurrent replaces/adds cannot collide on
    /// <c>IX_portal_favorites_mac_kind_content</c> or produce a 500.
    /// </remarks>
    internal sealed class PortalFavoritesRepository : IPortalFavoritesRepository
    {
        private readonly FluxyDbContext _context;
        private readonly TimeProvider _time;

        /// <summary>Initializes a new instance of the <see cref="PortalFavoritesRepository"/> class.</summary>
        /// <param name="context">Context the rows are read from and written through.</param>
        /// <param name="time">Clock the audit timestamps are read from.</param>
        public PortalFavoritesRepository(FluxyDbContext context, TimeProvider time)
        {
            _context = context;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<Guid>> ListIdsAsync(
            string mac,
            PortalFavoriteKind kind,
            CancellationToken cancellationToken = default)
            => await _context.PortalFavorites
                .AsNoTracking()
                .Where(row => row.Mac == mac && row.ContentKind == kind)
                .OrderBy(row => row.CreatedAt)
                .ThenBy(row => row.Id)
                .Select(row => row.ContentId)
                .ToListAsync(cancellationToken);

        /// <inheritdoc />
        public async Task ReplaceKindAsync(
            string mac,
            PortalFavoriteKind kind,
            IReadOnlyCollection<Guid> contentIds,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existing = _context.Database.CurrentTransaction;
            IDbContextTransaction? own = existing is null
                ? await _context.Database.BeginTransactionAsync(cancellationToken)
                : null;

            try
            {
                // Serialize concurrent replaces/adds for the same MAC and kind. The lock is
                // transaction-scoped, so it is released on commit/rollback.
                var lockKey = "portal-favorites:" + mac + ":" + (short)kind;
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtext({lockKey}))",
                    cancellationToken);

                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM portal_favorites WHERE mac = {mac} AND content_kind = {(short)kind}",
                    cancellationToken);

                var now = _time.GetUtcNow();

                foreach (var contentId in contentIds.Distinct())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"""
                        INSERT INTO portal_favorites (id, mac, content_kind, content_id, created_at, updated_at)
                        VALUES ({Guid.NewGuid()}, {mac}, {(short)kind}, {contentId}, {now}, {now})
                        ON CONFLICT (mac, content_kind, content_id) DO NOTHING
                        """,
                        cancellationToken);
                }

                if (own is not null)
                {
                    await own.CommitAsync(cancellationToken);
                }
            }
            catch
            {
                if (own is not null)
                {
                    await own.RollbackAsync(cancellationToken);
                }

                throw;
            }
            finally
            {
                if (own is not null)
                {
                    await own.DisposeAsync();
                }
            }
        }

        /// <inheritdoc />
        public async Task AddAsync(
            string mac,
            PortalFavoriteKind kind,
            Guid contentId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = _time.GetUtcNow();

            // Idempotent under concurrency: a duplicate add is success, never a unique violation.
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO portal_favorites (id, mac, content_kind, content_id, created_at, updated_at)
                VALUES ({Guid.NewGuid()}, {mac}, {(short)kind}, {contentId}, {now}, {now})
                ON CONFLICT (mac, content_kind, content_id) DO NOTHING
                """,
                cancellationToken);
        }

        /// <inheritdoc />
        public async Task RemoveAsync(
            string mac,
            PortalFavoriteKind kind,
            Guid contentId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM portal_favorites WHERE mac = {mac} AND content_kind = {(short)kind} AND content_id = {contentId}",
                cancellationToken);
        }
    }
}
