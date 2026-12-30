using Fluxy.Core.Playlists.Repositories;
using Fluxy.Core.Playlists.Rows;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.DataAccess.Context;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IPlaylistRepository"/>: untracked, bouquet-scoped
    /// reads of active content for the public playlist document.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each content kind is one query ordered by bouquet position, then the membership's junction
    /// position, then the content identifier - the traversal the playlist document emits. The
    /// membership table is filtered to the effective bouquet identifiers and joined to the
    /// content table filtered to its visible state (<c>Running</c> for streams, <c>Active</c>
    /// for on-demand, series and episodes).
    /// </para>
    /// <para>
    /// Only the public document fields are projected: display name, category name, logo or
    /// poster, the EPG pair, the stored Enigma2 service reference, the stream kind and the first
    /// source URL (needed solely for the Redirect original-type rule). Restream settings, active
    /// source, transcoding/server references and every other admin field never leave the table.
    /// The category name is read through the content's category navigation, so no separate
    /// category query is needed.
    /// </para>
    /// </remarks>
    internal sealed class PlaylistRepository : IPlaylistRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlaylistRepository"/> class.
        /// </summary>
        /// <param name="context">Context the rows are read from.</param>
        public PlaylistRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlaylistVideoStreamRow>> ListVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return [];
            }

            var query =
                from link in _context.BouquetVideoStreams.AsNoTracking()
                where bouquets.Contains(link.BouquetId)
                join bouquet in _context.Bouquets.AsNoTracking()
                    on link.BouquetId equals bouquet.Id
                join stream in _context.VideoStreams.AsNoTracking()
                    on link.VideoStreamId equals stream.Id
                where stream.Status == VideoStreamStatus.Running
                orderby bouquet.SortOrder, bouquet.Id, link.SortOrder, stream.Id
                select new PlaylistVideoStreamRow
                {
                    BouquetId = link.BouquetId,
                    Id = stream.Id,
                    Name = stream.Name,
                    CategoryName = stream.Category!.Name,
                    LogoUrl = stream.LogoUrl,
                    EpgSourceId = stream.EpgSourceId,
                    EpgChannelKey = stream.EpgChannelKey,
                    Enigma2Sid = stream.Enigma2Sid,
                    Type = stream.Type,
                    FirstSource = _context.VideoStreamSources
                        .Where(source => source.StreamId == stream.Id)
                        .OrderBy(source => source.Position)
                        .Select(source => source.Url)
                        .FirstOrDefault()
                };

            return await query.ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlaylistAudioStreamRow>> ListAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return [];
            }

            var query =
                from link in _context.BouquetAudioStreams.AsNoTracking()
                where bouquets.Contains(link.BouquetId)
                join bouquet in _context.Bouquets.AsNoTracking()
                    on link.BouquetId equals bouquet.Id
                join stream in _context.AudioStreams.AsNoTracking()
                    on link.AudioStreamId equals stream.Id
                where stream.Status == AudioStreamStatus.Running
                orderby bouquet.SortOrder, bouquet.Id, link.SortOrder, stream.Id
                select new PlaylistAudioStreamRow
                {
                    BouquetId = link.BouquetId,
                    Id = stream.Id,
                    Name = stream.Name,
                    CategoryName = stream.Category!.Name,
                    LogoUrl = stream.LogoUrl,
                    Enigma2Sid = stream.Enigma2Sid,
                    Type = stream.Type,
                    FirstSource = _context.AudioStreamSources
                        .Where(source => source.StreamId == stream.Id)
                        .OrderBy(source => source.Position)
                        .Select(source => source.Url)
                        .FirstOrDefault()
                };

            return await query.ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlaylistVodRow>> ListVodItemsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return [];
            }

            var query =
                from link in _context.BouquetVodItems.AsNoTracking()
                where bouquets.Contains(link.BouquetId)
                join bouquet in _context.Bouquets.AsNoTracking()
                    on link.BouquetId equals bouquet.Id
                join item in _context.VodItems.AsNoTracking()
                    on link.VodItemId equals item.Id
                where item.Status == VodStatus.Active
                orderby bouquet.SortOrder, bouquet.Id, link.SortOrder, item.Id
                select new PlaylistVodRow
                {
                    BouquetId = link.BouquetId,
                    Id = item.Id,
                    Name = item.Name,
                    CategoryName = item.Category!.Name,
                    PosterUrl = item.PosterUrl
                };

            return await query.ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlaylistSeriesRow>> ListSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return [];
            }

            var query =
                from link in _context.BouquetSeries.AsNoTracking()
                where bouquets.Contains(link.BouquetId)
                join bouquet in _context.Bouquets.AsNoTracking()
                    on link.BouquetId equals bouquet.Id
                join series in _context.Series.AsNoTracking()
                    on link.SeriesId equals series.Id
                where series.Status == SeriesStatus.Active
                orderby bouquet.SortOrder, bouquet.Id, link.SortOrder, series.Id
                select new PlaylistSeriesRow
                {
                    BouquetId = link.BouquetId,
                    Id = series.Id,
                    Name = series.Name,
                    CategoryName = series.Category!.Name,
                    PosterUrl = series.PosterUrl
                };

            return await query.ToListAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<PlaylistEpisodeRow>> ListActiveEpisodesAsync(
            IReadOnlyCollection<Guid> seriesIds,
            CancellationToken cancellationToken = default)
        {
            var ids = seriesIds.Distinct().ToList();

            if (ids.Count == 0)
            {
                return [];
            }

            return await _context.Episodes
                .AsNoTracking()
                .Where(episode => ids.Contains(episode.SeriesId)
                    && episode.Status == EpisodeStatus.Active)
                .OrderBy(episode => episode.SeasonNumber)
                .ThenBy(episode => episode.EpisodeNumber)
                .ThenBy(episode => episode.Id)
                .Select(episode => new PlaylistEpisodeRow
                {
                    SeriesId = episode.SeriesId,
                    Id = episode.Id,
                    SeasonNumber = episode.SeasonNumber,
                    EpisodeNumber = episode.EpisodeNumber,
                    Name = episode.Name,
                    ImageUrl = episode.ImageUrl
                })
                .ToListAsync(cancellationToken);
        }
    }
}
