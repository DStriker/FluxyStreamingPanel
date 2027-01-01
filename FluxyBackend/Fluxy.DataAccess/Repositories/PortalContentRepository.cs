using Fluxy.Core.Content.Enums;
using Fluxy.Core.Portal.Repositories;
using Fluxy.Core.Portal.Rows;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.DataAccess.Context;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IPortalContentRepository"/>: effective bouquets and
    /// the safe projections of visible running/active content used by the Stalker portal actions.
    /// </summary>
    /// <remarks>
    /// Bouquet visibility is the same EXISTS predicate the public Player API uses, so content held
    /// by several effective bouquets is never duplicated. Projections carry no source or other
    /// admin-only columns.
    /// </remarks>
    internal sealed class PortalContentRepository : IPortalContentRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>Initializes a new instance of the <see cref="PortalContentRepository"/> class.</summary>
        /// <param name="context">Context the rows are read from.</param>
        public PortalContentRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<Guid>> GetEffectiveBouquetIdsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken = default)
        {
            var subscription = await _context.Subscriptions
                .AsNoTracking()
                .Where(entry => entry.Id == subscriptionId)
                .Select(entry => new { entry.TariffPlanId })
                .FirstOrDefaultAsync(cancellationToken);

            if (subscription is null)
            {
                return [];
            }

            if (subscription.TariffPlanId is { } planId)
            {
                return await _context.TariffPlanBouquets
                    .AsNoTracking()
                    .Where(link => link.TariffPlanId == planId)
                    .Select(link => link.BouquetId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
            }

            return await _context.SubscriptionBouquets
                .AsNoTracking()
                .Where(link => link.SubscriptionId == subscriptionId)
                .Select(link => link.BouquetId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalCategoryRow>> ListCategoriesAsync(
            ContentType type,
            CancellationToken cancellationToken = default)
            => await _context.ContentCategories
                .AsNoTracking()
                .Where(category => category.Type == type)
                .OrderBy(category => category.Name)
                .ThenBy(category => category.Id)
                .Select(category => new PortalCategoryRow
                {
                    Id = category.Id,
                    Name = category.Name
                })
                .ToListAsync(cancellationToken);

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalVideoStreamRow>> ListVisibleVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return [];
            }

            return await _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Status == VideoStreamStatus.Running
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new PortalVideoStreamRow
                {
                    Id = stream.Id,
                    Name = stream.Name,
                    LogoUrl = stream.LogoUrl,
                    CategoryId = stream.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == stream.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    ArchiveDays = stream.ArchiveDays,
                    EpgSourceId = stream.EpgSourceId,
                    EpgChannelKey = stream.EpgChannelKey,
                    CreatedAt = stream.CreatedAt
                })
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<PortalVideoStreamRow?> GetVisibleVideoStreamAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Id == id
                    && stream.Status == VideoStreamStatus.Running
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new PortalVideoStreamRow
                {
                    Id = stream.Id,
                    Name = stream.Name,
                    LogoUrl = stream.LogoUrl,
                    CategoryId = stream.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == stream.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    ArchiveDays = stream.ArchiveDays,
                    EpgSourceId = stream.EpgSourceId,
                    EpgChannelKey = stream.EpgChannelKey,
                    CreatedAt = stream.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalVodRow>> ListVisibleVodAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return [];
            }

            return await _context.VodItems
                .AsNoTracking()
                .Where(item =>
                    item.Status == VodStatus.Active
                    && _context.BouquetVodItems.Any(link =>
                        link.VodItemId == item.Id && bouquets.Contains(link.BouquetId)))
                .Select(item => new PortalVodRow
                {
                    Id = item.Id,
                    Name = item.Name,
                    CategoryId = item.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == item.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    PosterUrl = item.PosterUrl,
                    BackdropUrl = item.BackdropUrl,
                    Plot = item.Plot,
                    Genres = item.Genres,
                    ReleaseDate = item.ReleaseDate,
                    Rating = item.Rating,
                    CreatedAt = item.CreatedAt
                })
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<PortalVodRow?> GetVisibleVodAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.VodItems
                .AsNoTracking()
                .Where(item =>
                    item.Id == id
                    && item.Status == VodStatus.Active
                    && _context.BouquetVodItems.Any(link =>
                        link.VodItemId == item.Id && bouquets.Contains(link.BouquetId)))
                .Select(item => new PortalVodRow
                {
                    Id = item.Id,
                    Name = item.Name,
                    CategoryId = item.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == item.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    PosterUrl = item.PosterUrl,
                    BackdropUrl = item.BackdropUrl,
                    Plot = item.Plot,
                    Genres = item.Genres,
                    ReleaseDate = item.ReleaseDate,
                    Rating = item.Rating,
                    CreatedAt = item.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalSeriesRow>> ListVisibleSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return [];
            }

            return await _context.Series
                .AsNoTracking()
                .Where(series =>
                    series.Status == SeriesStatus.Active
                    && _context.BouquetSeries.Any(link =>
                        link.SeriesId == series.Id && bouquets.Contains(link.BouquetId)))
                .Select(series => new PortalSeriesRow
                {
                    Id = series.Id,
                    Name = series.Name,
                    CategoryId = series.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == series.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    PosterUrl = series.PosterUrl,
                    BackdropUrl = series.BackdropUrl,
                    Plot = series.Plot,
                    Genres = series.Genres,
                    ReleaseDate = series.ReleaseDate,
                    Rating = series.Rating,
                    CreatedAt = series.CreatedAt
                })
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<PortalSeriesRow?> GetVisibleSeriesAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.Series
                .AsNoTracking()
                .Where(series =>
                    series.Id == id
                    && series.Status == SeriesStatus.Active
                    && _context.BouquetSeries.Any(link =>
                        link.SeriesId == series.Id && bouquets.Contains(link.BouquetId)))
                .Select(series => new PortalSeriesRow
                {
                    Id = series.Id,
                    Name = series.Name,
                    CategoryId = series.CategoryId,
                    CategoryName = _context.ContentCategories
                        .Where(category => category.Id == series.CategoryId)
                        .Select(category => category.Name)
                        .First(),
                    PosterUrl = series.PosterUrl,
                    BackdropUrl = series.BackdropUrl,
                    Plot = series.Plot,
                    Genres = series.Genres,
                    ReleaseDate = series.ReleaseDate,
                    Rating = series.Rating,
                    CreatedAt = series.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalEpisodeRow>> ListVisibleEpisodesAsync(
            Guid seriesId,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return [];
            }

            var seriesVisible = await _context.Series
                .AsNoTracking()
                .AnyAsync(
                    series =>
                        series.Id == seriesId
                        && series.Status == SeriesStatus.Active
                        && _context.BouquetSeries.Any(link =>
                            link.SeriesId == series.Id && bouquets.Contains(link.BouquetId)),
                    cancellationToken);

            if (!seriesVisible)
            {
                return [];
            }

            return await _context.Episodes
                .AsNoTracking()
                .Where(episode =>
                    episode.SeriesId == seriesId
                    && episode.Status == EpisodeStatus.Active)
                .OrderBy(episode => episode.SeasonNumber)
                .ThenBy(episode => episode.EpisodeNumber)
                .ThenBy(episode => episode.Id)
                .Select(episode => new PortalEpisodeRow
                {
                    Id = episode.Id,
                    SeriesId = episode.SeriesId,
                    SeasonNumber = episode.SeasonNumber,
                    EpisodeNumber = episode.EpisodeNumber,
                    Name = episode.Name,
                    ImageUrl = episode.ImageUrl,
                    Plot = episode.Plot,
                    ReleaseDate = episode.ReleaseDate,
                    Rating = episode.Rating
                })
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<PortalEpisodeRow?> GetVisibleEpisodeAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = Distinct(bouquetIds);

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.Episodes
                .AsNoTracking()
                .Where(episode =>
                    episode.Id == id
                    && episode.Status == EpisodeStatus.Active
                    && _context.Series.Any(series =>
                        series.Id == episode.SeriesId
                        && series.Status == SeriesStatus.Active
                        && _context.BouquetSeries.Any(link =>
                            link.SeriesId == series.Id && bouquets.Contains(link.BouquetId))))
                .Select(episode => new PortalEpisodeRow
                {
                    Id = episode.Id,
                    SeriesId = episode.SeriesId,
                    SeasonNumber = episode.SeasonNumber,
                    EpisodeNumber = episode.EpisodeNumber,
                    Name = episode.Name,
                    ImageUrl = episode.ImageUrl,
                    Plot = episode.Plot,
                    ReleaseDate = episode.ReleaseDate,
                    Rating = episode.Rating
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PortalProgrammeRow>> ListProgrammesAsync(
            Guid sourceId,
            string channelKey,
            CancellationToken cancellationToken = default)
            => await _context.EpgData
                .AsNoTracking()
                .Where(programme =>
                    programme.SourceId == sourceId
                    && programme.ChannelId == channelKey)
                .OrderBy(programme => programme.StartDate)
                .ThenBy(programme => programme.Id)
                .Select(programme => new PortalProgrammeRow
                {
                    Id = programme.Id,
                    ChannelId = programme.ChannelId,
                    Title = programme.Title,
                    Description = programme.Description,
                    StartDate = programme.StartDate,
                    EndDate = programme.EndDate
                })
                .ToListAsync(cancellationToken);

        private static List<Guid> Distinct(IReadOnlyCollection<Guid> bouquetIds)
            => bouquetIds.Distinct().ToList();
    }
}
