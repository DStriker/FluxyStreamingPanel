using Fluxy.Core.Content.Enums;
using Fluxy.Core.PlayerApi.Repositories;
using Fluxy.Core.PlayerApi.Rows;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.DataAccess.Context;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IPlayerApiRepository"/>: subscription-scoped,
    /// active-only, untracked projections over the existing content tables.
    /// </summary>
    /// <remarks>
    /// Bouquet visibility is expressed as an EXISTS predicate over the membership table rather
    /// than a join, so content held by several effective bouquets is never duplicated and the
    /// count before paging matches the page. Every page order ends with the identifier.
    /// </remarks>
    internal sealed class PlayerApiRepository : IPlayerApiRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlayerApiRepository"/> class.
        /// </summary>
        /// <param name="context">Context the rows are read from.</param>
        public PlayerApiRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<Guid>> GetEffectiveBouquetIdsAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
        {
            var subscription = await _context.Subscriptions
                .AsNoTracking()
                .Where(entry => entry.PlaylistId == playlistId)
                .Select(entry => new { entry.Id, entry.TariffPlanId })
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
                .Where(link => link.SubscriptionId == subscription.Id)
                .Select(link => link.BouquetId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<SubscriptionOutputFormat> GetEffectiveOutputFormatsAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
        {
            var subscription = await _context.Subscriptions
                .AsNoTracking()
                .Where(entry => entry.PlaylistId == playlistId)
                .Select(entry => new { entry.Id, entry.TariffPlanId, entry.OutputFormats })
                .FirstOrDefaultAsync(cancellationToken);

            if (subscription is null)
            {
                return SubscriptionOutputFormat.None;
            }

            if (subscription.TariffPlanId is not { } planId)
            {
                return subscription.OutputFormats;
            }

            var plan = await _context.TariffPlans
                .AsNoTracking()
                .Where(entry => entry.Id == planId)
                .Select(entry => new { entry.OutputMpegTs, entry.OutputHls })
                .FirstOrDefaultAsync(cancellationToken);

            if (plan is null)
            {
                return SubscriptionOutputFormat.None;
            }

            var formats = SubscriptionOutputFormat.None;

            if (plan.OutputMpegTs)
            {
                formats |= SubscriptionOutputFormat.MpegTs;
            }

            if (plan.OutputHls)
            {
                formats |= SubscriptionOutputFormat.Hls;
            }

            return formats;
        }

        /// <inheritdoc />
        public async Task<PlayerApiPageRow<PlayerApiVideoStreamRow>> GetVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return EmptyPage<PlayerApiVideoStreamRow>();
            }

            var query = _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Status == VideoStreamStatus.Running
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)));

            if (categoryId is { } wanted)
            {
                query = query.Where(stream => stream.CategoryId == wanted);
            }

            var total = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderBy(stream => stream.Name)
                .ThenBy(stream => stream.Id)
                .Skip((int)Math.Min((long)(page - 1) * limit, int.MaxValue))
                .Take(limit)
                .Select(stream => new PlayerApiVideoStreamRow
                {
                    Id = stream.Id,
                    Name = stream.Name,
                    LogoUrl = stream.LogoUrl,
                    CategoryId = stream.CategoryId,
                    EpgSourceId = stream.EpgSourceId,
                    EpgChannelKey = stream.EpgChannelKey,
                    ArchiveDays = stream.ArchiveDays,
                    CreatedAt = stream.CreatedAt,
                    Type = stream.Type
                })
                .ToListAsync(cancellationToken);

            return new PlayerApiPageRow<PlayerApiVideoStreamRow>
            {
                Items = items,
                Total = total
            };
        }

        /// <inheritdoc />
        public async Task<PlayerApiPageRow<PlayerApiAudioStreamRow>> GetAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return EmptyPage<PlayerApiAudioStreamRow>();
            }

            var query = _context.AudioStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Status == AudioStreamStatus.Running
                    && _context.BouquetAudioStreams.Any(link =>
                        link.AudioStreamId == stream.Id && bouquets.Contains(link.BouquetId)));

            if (categoryId is { } wanted)
            {
                query = query.Where(stream => stream.CategoryId == wanted);
            }

            var total = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderBy(stream => stream.Name)
                .ThenBy(stream => stream.Id)
                .Skip((int)Math.Min((long)(page - 1) * limit, int.MaxValue))
                .Take(limit)
                .Select(stream => new PlayerApiAudioStreamRow
                {
                    Id = stream.Id,
                    Name = stream.Name,
                    LogoUrl = stream.LogoUrl,
                    CategoryId = stream.CategoryId,
                    CreatedAt = stream.CreatedAt
                })
                .ToListAsync(cancellationToken);

            return new PlayerApiPageRow<PlayerApiAudioStreamRow>
            {
                Items = items,
                Total = total
            };
        }

        /// <inheritdoc />
        public async Task<PlayerApiPageRow<PlayerApiCategoryRow>> GetCategoriesAsync(
            ContentType type,
            IReadOnlyCollection<Guid> bouquetIds,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return EmptyPage<PlayerApiCategoryRow>();
            }

            IQueryable<ContentCategoryEntity> query = _context.ContentCategories
                .AsNoTracking()
                .Where(category => category.Type == type);

            query = type switch
            {
                ContentType.VideoStream => query.Where(category =>
                    _context.VideoStreams.Any(stream =>
                        stream.CategoryId == category.Id
                        && stream.Status == VideoStreamStatus.Running
                        && _context.BouquetVideoStreams.Any(link =>
                            link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))),

                ContentType.AudioStream => query.Where(category =>
                    _context.AudioStreams.Any(stream =>
                        stream.CategoryId == category.Id
                        && stream.Status == AudioStreamStatus.Running
                        && _context.BouquetAudioStreams.Any(link =>
                            link.AudioStreamId == stream.Id && bouquets.Contains(link.BouquetId)))),

                ContentType.VideoOnDemand => query.Where(category =>
                    _context.VodItems.Any(item =>
                        item.CategoryId == category.Id
                        && item.Status == VodStatus.Active
                        && _context.BouquetVodItems.Any(link =>
                            link.VodItemId == item.Id && bouquets.Contains(link.BouquetId)))),

                ContentType.Series => query.Where(category =>
                    _context.Series.Any(series =>
                        series.CategoryId == category.Id
                        && series.Status == SeriesStatus.Active
                        && _context.BouquetSeries.Any(link =>
                            link.SeriesId == series.Id && bouquets.Contains(link.BouquetId)))),

                _ => throw new ArgumentOutOfRangeException(
                    nameof(type),
                    type,
                    "Unknown content type.")
            };

            var total = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderBy(category => category.SortOrder)
                .ThenBy(category => category.Id)
                .Skip((int)Math.Min((long)(page - 1) * limit, int.MaxValue))
                .Take(limit)
                .Select(category => new PlayerApiCategoryRow
                {
                    Id = category.Id,
                    Name = category.Name
                })
                .ToListAsync(cancellationToken);

            return new PlayerApiPageRow<PlayerApiCategoryRow>
            {
                Items = items,
                Total = total
            };
        }

        /// <inheritdoc />
        public async Task<PlayerApiPageRow<PlayerApiVodListRow>> GetVodsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return EmptyPage<PlayerApiVodListRow>();
            }

            var query = _context.VodItems
                .AsNoTracking()
                .Where(item =>
                    item.Status == VodStatus.Active
                    && _context.BouquetVodItems.Any(link =>
                        link.VodItemId == item.Id && bouquets.Contains(link.BouquetId)));

            if (categoryId is { } wanted)
            {
                query = query.Where(item => item.CategoryId == wanted);
            }

            var total = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderBy(item => item.Name)
                .ThenBy(item => item.Id)
                .Skip((int)Math.Min((long)(page - 1) * limit, int.MaxValue))
                .Take(limit)
                .Select(item => new PlayerApiVodListRow
                {
                    Id = item.Id,
                    Name = item.Name,
                    CategoryId = item.CategoryId,
                    PosterUrl = item.PosterUrl,
                    Rating = item.Rating,
                    CreatedAt = item.CreatedAt
                })
                .ToListAsync(cancellationToken);

            return new PlayerApiPageRow<PlayerApiVodListRow>
            {
                Items = items,
                Total = total
            };
        }

        /// <inheritdoc />
        public async Task<PlayerApiPageRow<PlayerApiSeriesListRow>> GetSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return EmptyPage<PlayerApiSeriesListRow>();
            }

            var query = _context.Series
                .AsNoTracking()
                .Where(series =>
                    series.Status == SeriesStatus.Active
                    && _context.BouquetSeries.Any(link =>
                        link.SeriesId == series.Id && bouquets.Contains(link.BouquetId)));

            if (categoryId is { } wanted)
            {
                query = query.Where(series => series.CategoryId == wanted);
            }

            var total = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderBy(series => series.Name)
                .ThenBy(series => series.Id)
                .Skip((int)Math.Min((long)(page - 1) * limit, int.MaxValue))
                .Take(limit)
                .Select(series => new PlayerApiSeriesListRow
                {
                    Id = series.Id,
                    Name = series.Name,
                    CategoryId = series.CategoryId,
                    PosterUrl = series.PosterUrl,
                    Rating = series.Rating,
                    CreatedAt = series.CreatedAt
                })
                .ToListAsync(cancellationToken);

            return new PlayerApiPageRow<PlayerApiSeriesListRow>
            {
                Items = items,
                Total = total
            };
        }

        /// <inheritdoc />
        public async Task<PlayerApiVodInfoRow?> GetVodInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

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
                .Select(item => new PlayerApiVodInfoRow
                {
                    Id = item.Id,
                    Name = item.Name,
                    CategoryId = item.CategoryId,
                    Genres = item.Genres,
                    PosterUrl = item.PosterUrl,
                    Rating = item.Rating,
                    ImdbId = item.ImdbId,
                    BackdropUrl = item.BackdropUrl,
                    Plot = item.Plot,
                    Cast = item.Cast,
                    Director = item.Director,
                    ReleaseDate = item.ReleaseDate,
                    CountryCode = item.CountryCode,
                    CreatedAt = item.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<PlayerApiSeriesInfoRow?> GetSeriesInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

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
                .Select(series => new PlayerApiSeriesInfoRow
                {
                    Id = series.Id,
                    Name = series.Name,
                    CategoryId = series.CategoryId,
                    Genres = series.Genres,
                    PosterUrl = series.PosterUrl,
                    Rating = series.Rating,
                    ImdbId = series.ImdbId,
                    BackdropUrl = series.BackdropUrl,
                    Plot = series.Plot,
                    Cast = series.Cast,
                    Director = series.Director,
                    ReleaseDate = series.ReleaseDate,
                    CountryCode = series.CountryCode,
                    CreatedAt = series.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlayerApiEpisodeRow>> ListActiveEpisodesAsync(
            Guid seriesId,
            CancellationToken cancellationToken = default)
            => await _context.Episodes
                .AsNoTracking()
                .Where(episode =>
                    episode.SeriesId == seriesId
                    && episode.Status == EpisodeStatus.Active)
                .OrderBy(episode => episode.SeasonNumber)
                .ThenBy(episode => episode.EpisodeNumber)
                .ThenBy(episode => episode.Id)
                .Select(episode => new PlayerApiEpisodeRow
                {
                    Id = episode.Id,
                    SeasonNumber = episode.SeasonNumber,
                    EpisodeNumber = episode.EpisodeNumber,
                    Name = episode.Name,
                    ImdbId = episode.ImdbId,
                    ImageUrl = episode.ImageUrl,
                    Plot = episode.Plot,
                    ReleaseDate = episode.ReleaseDate,
                    Rating = episode.Rating
                })
                .ToListAsync(cancellationToken);

        /// <inheritdoc />
        public async Task<PlayerApiEpgTargetRow?> GetVisibleRunningVideoStreamAsync(
            Guid videoStreamId,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = DistinctBouquets(bouquetIds);

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Id == videoStreamId
                    && stream.Status == VideoStreamStatus.Running
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new PlayerApiEpgTargetRow
                {
                    Id = stream.Id,
                    EpgSourceId = stream.EpgSourceId,
                    EpgChannelKey = stream.EpgChannelKey,
                    ArchiveDays = stream.ArchiveDays
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlayerApiProgrammeRow>> ListProgrammesAsync(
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
                .Select(programme => new PlayerApiProgrammeRow
                {
                    Id = programme.Id,
                    ChannelId = programme.ChannelId,
                    Title = programme.Title,
                    Language = programme.Language,
                    StartDate = programme.StartDate,
                    EndDate = programme.EndDate,
                    Description = programme.Description
                })
                .ToListAsync(cancellationToken);

        /// <inheritdoc />
        public Task<int> CountActiveConnectionsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken = default)
            => _context.ConnectionLogs
                .AsNoTracking()
                .CountAsync(
                    log => log.SubscriptionId == subscriptionId && log.EndedAt == null,
                    cancellationToken);

        private static List<Guid> DistinctBouquets(IReadOnlyCollection<Guid> bouquetIds)
            => bouquetIds.Distinct().ToList();

        private static PlayerApiPageRow<T> EmptyPage<T>()
            => new()
            {
                Items = [],
                Total = 0
            };
    }
}
