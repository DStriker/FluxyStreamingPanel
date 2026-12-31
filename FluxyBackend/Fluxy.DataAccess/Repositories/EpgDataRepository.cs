using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Users.Enums;
using Fluxy.DataAccess.Context;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IEpgDataRepository"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The snapshot replacement runs inside the caller's transaction: the delete of the
    /// source's old rows, the insertion of the new used-channel rows and the update of the
    /// source's refresh moment (with legacy raw guide data cleared) all roll back together when
    /// anything fails before <c>SaveChangesAsync</c>. The stale prune, unused-channel cleanup
    /// and raw-data clear are deliberately the opposite - immediate <c>ExecuteDelete</c>/
    /// <c>ExecuteUpdate</c> operations that need no save, leave the source timestamps alone and
    /// cannot be rolled back by the unit of work outside a transaction.
    /// </para>
    /// <para>
    /// The guide reads are shaped for the public endpoint: configured streams across every
    /// status, and programmes selected by the exact source-and-channel pair because a channel
    /// key alone is ambiguous between two guides.
    /// </para>
    /// </remarks>
    internal sealed class EpgDataRepository : IEpgDataRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgDataRepository"/> class.
        /// </summary>
        /// <param name="context">Context the rows are read from and staged in.</param>
        public EpgDataRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(
            CancellationToken cancellationToken = default)
            => await _context.EpgSources
                .AsNoTracking()
                .OrderBy(source => source.Name)
                .Select(source => new EpgRefreshSourceRow
                {
                    Id = source.Id,
                    Name = source.Name,
                    Url = source.Url,
                    DaysKeep = source.DaysKeep,
                    LastEpgUpdatedAt = source.LastEpgUpdatedAt
                })
                .ToListAsync(cancellationToken);

        /// <inheritdoc />
        public async Task ReplaceForSourceAsync(
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken = default)
        {
            // ExecuteDelete runs immediately on the caller's transaction, so the rollback when
            // the source is missing or SaveChanges fails restores the rows that were there.
            await _context.EpgData
                .Where(programme => programme.SourceId == sourceId)
                .ExecuteDeleteAsync(cancellationToken);

            var source = await _context.EpgSources.FindAsync([sourceId], cancellationToken)
                ?? throw new InvalidOperationException(
                    $"The guide source {sourceId} no longer exists.");

            if (programmes.Count > 0)
            {
                _context.EpgData.AddRange(programmes.Select(programme => new EpgDataEntity
                {
                    SourceId = sourceId,
                    ChannelId = programme.ChannelId,
                    Title = programme.Title,
                    Language = programme.Language,
                    StartDate = programme.StartDate,
                    EndDate = programme.EndDate,
                    Description = programme.Description
                }));
            }

            // The full decoded XML is never stored; a legacy value on the tracked row is
            // cleared on success. The audit hook moves updated_at for the tracked source row;
            // the repository never saves on its own.
            source.RawData = null;
            source.LastEpgUpdatedAt = refreshedAt;
        }

        /// <inheritdoc />
        public Task<int> PruneAsync(
            Guid sourceId,
            DateTimeOffset cutoff,
            CancellationToken cancellationToken = default)
            => _context.EpgData
                .Where(programme => programme.SourceId == sourceId && programme.EndDate < cutoff)
                .ExecuteDeleteAsync(cancellationToken);

        /// <inheritdoc />
        public Task<int> PruneUnusedAsync(
            Guid sourceId,
            CancellationToken cancellationToken = default)
            => _context.EpgData
                .Where(programme =>
                    programme.SourceId == sourceId
                    && !_context.VideoStreams.Any(stream =>
                        stream.EpgSourceId == sourceId
                        && stream.EpgChannelKey != null
                        && stream.EpgChannelKey == programme.ChannelId))
                .ExecuteDeleteAsync(cancellationToken);

        /// <inheritdoc />
        public Task<int> ClearRawDataAsync(
            Guid sourceId,
            CancellationToken cancellationToken = default)
            => _context.EpgSources
                .Where(source => source.Id == sourceId && source.RawData != null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        source => source.RawData,
                        (string?)null),
                    cancellationToken);

        /// <inheritdoc />
        public async Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(
            CancellationToken cancellationToken = default)
        {
            var rows = await (
                from stream in _context.VideoStreams.AsNoTracking()
                join source in _context.EpgSources.AsNoTracking()
                    on stream.EpgSourceId equals (Guid?)source.Id
                where stream.EpgSourceId != null && stream.EpgChannelKey != null
                select new EpgGuideChannelRow
                {
                    SourceId = source.Id,
                    ChannelKey = stream.EpgChannelKey ?? string.Empty,
                    StreamName = stream.Name,
                    LogoUrl = stream.LogoUrl,
                    SourceLastEpgUpdatedAt = source.LastEpgUpdatedAt
                })
                .ToListAsync(cancellationToken);

            // PostgreSQL's Trim() removes spaces but not tabs, newlines or Unicode whitespace,
            // so the shared VideoStreamEpg.Configured rule is applied in memory to match the
            // IsNullOrWhiteSpace predicate the rest of the installation uses.
            return rows
                .Where(row => VideoStreamEpg.Configured(row.SourceId, row.ChannelKey))
                .ToList();
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<EpgData>> ListProgrammesAsync(
            IReadOnlyCollection<EpgGuideMapping> mappings,
            CancellationToken cancellationToken = default)
        {
            if (mappings.Count == 0)
            {
                return [];
            }

            // One query per selected source with the exact channel keys selected for it. A key
            // list from the closure is translated to a database IN/ANY predicate, so a channel
            // key that exists only in a non-selected source is never returned.
            var rows = new List<EpgData>();

            foreach (var group in mappings.GroupBy(mapping => mapping.SourceId))
            {
                var sourceId = group.Key;
                var channelIds = group
                    .Select(mapping => mapping.ChannelId)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                var selected = await _context.EpgData
                    .AsNoTracking()
                    .Where(programme =>
                        programme.SourceId == sourceId
                        && channelIds.Contains(programme.ChannelId))
                    .Select(programme => new EpgData
                    {
                        Id = programme.Id,
                        SourceId = programme.SourceId,
                        ChannelId = programme.ChannelId,
                        Title = programme.Title,
                        Language = programme.Language,
                        StartDate = programme.StartDate,
                        EndDate = programme.EndDate,
                        Description = programme.Description
                    })
                    .ToListAsync(cancellationToken);

                rows.AddRange(selected);
            }

            return rows;
        }

        /// <inheritdoc />
        public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
            => _context.Subscriptions
                .AsNoTracking()
                .Where(subscription => subscription.PlaylistId == playlistId)
                .Select(subscription => new EpgPlaylistAccessRow
                {
                    ExpireAt = subscription.ExpireAt,

                    // The same projection the subscription list answers with: the owner is
                    // blocked when its own status or its group's status is Blocked.
                    OwnerBlocked = _context.Users.Any(user =>
                        user.Id == subscription.UserId
                        && (user.Status == UserStatus.Blocked
                            || user.Group!.Status == UserStatus.Blocked)),

                    // A plan attached to the subscription overrides the stored flag; without a
                    // plan the stored flag is the truth.
                    EffectiveTrial = subscription.TariffPlanId == null
                        ? subscription.IsTrial
                        : _context.TariffPlans
                            .Where(plan => plan.Id == subscription.TariffPlanId)
                            .Select(plan => plan.IsTrial)
                            .First()
                })
                .FirstOrDefaultAsync(cancellationToken);

        /// <inheritdoc />
        public async Task<EpgData?> FindProgrammeAtAsync(
            Guid sourceId,
            string channelKey,
            DateTimeOffset instant,
            CancellationToken cancellationToken = default)
        {
            var row = await _context.EpgData
                .AsNoTracking()
                .Where(programme =>
                    programme.SourceId == sourceId
                    && programme.ChannelId == channelKey
                    && programme.StartDate <= instant
                    && programme.EndDate > instant)
                .OrderByDescending(programme => programme.StartDate)
                .ThenBy(programme => programme.Id)
                .FirstOrDefaultAsync(cancellationToken);

            return row?.ToModel();
        }
    }
}
