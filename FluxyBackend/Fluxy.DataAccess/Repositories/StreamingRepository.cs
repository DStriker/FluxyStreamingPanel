using Fluxy.Core.Archive.Models;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.DataAccess.Context;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IStreamingRepository"/>: effective-bouquet visibility
    /// lookups and the conditional active-source update.
    /// </summary>
    /// <remarks>
    /// Bouquet visibility uses the same EXISTS predicate over the membership tables as the Player
    /// API and playlist reads; the visibility contract therefore agrees with what those surfaces
    /// list. Every read is untracked and the active-source write only touches a row whose stored
    /// value differs.
    /// </remarks>
    internal sealed class StreamingRepository : IStreamingRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamingRepository"/> class.
        /// </summary>
        /// <param name="context">Context the rows are read and updated through.</param>
        public StreamingRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<RelayTarget?> FindVisibleTargetAsync(
            RelayTargetKind kind,
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return null;
            }

            return kind switch
            {
                RelayTargetKind.Video => await FindVideoAsync(id, bouquets, cancellationToken),
                RelayTargetKind.Audio => await FindAudioAsync(id, bouquets, cancellationToken),
                RelayTargetKind.Vod => await FindVodAsync(id, bouquets, cancellationToken),
                RelayTargetKind.Episode => await FindEpisodeAsync(id, bouquets, cancellationToken),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(kind),
                    kind,
                    "Unknown relay target kind.")
            };
        }

        /// <inheritdoc />
        public async Task<ArchiveStreamTarget?> FindArchiveTargetAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            var bouquets = bouquetIds.Distinct().ToList();

            if (bouquets.Count == 0)
            {
                return null;
            }

            return await _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Id == id
                    && stream.Status == VideoStreamStatus.Running
                    && stream.Type == VideoStreamType.Permanent
                    && stream.ArchiveDays > 0
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new ArchiveStreamTarget
                {
                    Id = stream.Id,
                    ProcessPid = stream.ProcessPid
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<bool> SetActiveSourceIfChangedAsync(
            RelayTargetKind kind,
            Guid streamId,
            string activeSource,
            CancellationToken cancellationToken = default)
        {
            var value = activeSource?.Trim() ?? string.Empty;

            switch (kind)
            {
                case RelayTargetKind.Video:
                    return await _context.VideoStreams
                        .Where(stream =>
                            stream.Id == streamId
                            && (stream.ActiveSource == null || stream.ActiveSource != value))
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(stream => stream.ActiveSource, value),
                            cancellationToken) > 0;

                case RelayTargetKind.Audio:
                    return await _context.AudioStreams
                        .Where(stream =>
                            stream.Id == streamId
                            && (stream.ActiveSource == null || stream.ActiveSource != value))
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(stream => stream.ActiveSource, value),
                            cancellationToken) > 0;

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(kind),
                        kind,
                        "Only video and audio streams carry an active source.");
            }
        }

        private async Task<RelayTarget?> FindVideoAsync(
            Guid id,
            List<Guid> bouquets,
            CancellationToken cancellationToken)
        {
            var row = await _context.VideoStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Id == id
                    && stream.Status == VideoStreamStatus.Running
                    && _context.BouquetVideoStreams.Any(link =>
                        link.VideoStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new { stream.Id, stream.Type, stream.ActiveSource, stream.ProcessPid })
                .FirstOrDefaultAsync(cancellationToken);

            if (row is null)
            {
                return null;
            }

            var sources = await _context.VideoStreamSources
                .AsNoTracking()
                .Where(source => source.StreamId == id)
                .OrderBy(source => source.Position)
                .Select(source => source.Url)
                .ToListAsync(cancellationToken);

            return new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = row.Id,
                Mode = row.Type switch
                {
                    VideoStreamType.OnDemand => RelayDeliveryMode.Relay,
                    VideoStreamType.Redirect => RelayDeliveryMode.Redirect,
                    VideoStreamType.Permanent or VideoStreamType.OnlineSeries
                        or VideoStreamType.VodPlaylist or VideoStreamType.FilePlaylist
                        => RelayDeliveryMode.Generated,
                    _ => RelayDeliveryMode.Deferred
                },
                Sources = sources,
                ActiveSource = row.ActiveSource,
                ProcessPid = row.ProcessPid
            };
        }

        private async Task<RelayTarget?> FindAudioAsync(
            Guid id,
            List<Guid> bouquets,
            CancellationToken cancellationToken)
        {
            var row = await _context.AudioStreams
                .AsNoTracking()
                .Where(stream =>
                    stream.Id == id
                    && stream.Status == AudioStreamStatus.Running
                    && _context.BouquetAudioStreams.Any(link =>
                        link.AudioStreamId == stream.Id && bouquets.Contains(link.BouquetId)))
                .Select(stream => new { stream.Id, stream.Type, stream.ActiveSource })
                .FirstOrDefaultAsync(cancellationToken);

            if (row is null)
            {
                return null;
            }

            var sources = await _context.AudioStreamSources
                .AsNoTracking()
                .Where(source => source.StreamId == id)
                .OrderBy(source => source.Position)
                .Select(source => source.Url)
                .ToListAsync(cancellationToken);

            return new RelayTarget
            {
                Kind = RelayTargetKind.Audio,
                Id = row.Id,
                Mode = row.Type switch
                {
                    AudioStreamType.OnDemand => RelayDeliveryMode.Relay,
                    AudioStreamType.Redirect => RelayDeliveryMode.Redirect,
                    _ => RelayDeliveryMode.Deferred
                },
                Sources = sources,
                ActiveSource = row.ActiveSource
            };
        }

        private async Task<RelayTarget?> FindVodAsync(
            Guid id,
            List<Guid> bouquets,
            CancellationToken cancellationToken)
        {
            var row = await _context.VodItems
                .AsNoTracking()
                .Where(item =>
                    item.Id == id
                    && item.Status == VodStatus.Active
                    && _context.BouquetVodItems.Any(link =>
                        link.VodItemId == item.Id && bouquets.Contains(link.BouquetId)))
                .Select(item => new { item.Id, item.Type, item.Source })
                .FirstOrDefaultAsync(cancellationToken);

            if (row is null)
            {
                return null;
            }

            return new RelayTarget
            {
                Kind = RelayTargetKind.Vod,
                Id = row.Id,
                Mode = row.Type is VodType.Redirect
                    ? RelayDeliveryMode.Redirect
                    : RelayDeliveryMode.Relay,
                Sources = [row.Source]
            };
        }

        private async Task<RelayTarget?> FindEpisodeAsync(
            Guid id,
            List<Guid> bouquets,
            CancellationToken cancellationToken)
        {
            var row = await _context.Episodes
                .AsNoTracking()
                .Where(episode =>
                    episode.Id == id
                    && episode.Status == EpisodeStatus.Active
                    && _context.Series.Any(series =>
                        series.Id == episode.SeriesId
                        && series.Status == SeriesStatus.Active
                        && _context.BouquetSeries.Any(link =>
                            link.SeriesId == series.Id && bouquets.Contains(link.BouquetId))))
                .Select(episode => new { episode.Id, episode.Type, episode.Source })
                .FirstOrDefaultAsync(cancellationToken);

            if (row is null)
            {
                return null;
            }

            return new RelayTarget
            {
                Kind = RelayTargetKind.Episode,
                Id = row.Id,
                Mode = row.Type is EpisodeType.Redirect
                    ? RelayDeliveryMode.Redirect
                    : RelayDeliveryMode.Relay,
                Sources = [row.Source]
            };
        }
    }
}
