using Fluxy.Core.Playlists.Repositories;
using Fluxy.Core.Playlists.Rows;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// In-memory playlist content repository for service tests: every list is configurable and
    /// the bouquet sets each call received are recorded.
    /// </summary>
    internal sealed class FakePlaylistRepository : IPlaylistRepository
    {
        public IReadOnlyList<PlaylistVideoStreamRow> Videos { get; set; } = [];

        public IReadOnlyList<PlaylistAudioStreamRow> Audios { get; set; } = [];

        public IReadOnlyList<PlaylistVodRow> Vods { get; set; } = [];

        public IReadOnlyList<PlaylistSeriesRow> Series { get; set; } = [];

        public IReadOnlyList<PlaylistEpisodeRow> Episodes { get; set; } = [];

        public List<IReadOnlyCollection<Guid>> BouquetCalls { get; } = [];

        public List<IReadOnlyCollection<Guid>> SeriesCalls { get; } = [];

        public Task<IReadOnlyList<PlaylistVideoStreamRow>> ListVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            BouquetCalls.Add(bouquetIds);

            return Task.FromResult(Videos);
        }

        public Task<IReadOnlyList<PlaylistAudioStreamRow>> ListAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            BouquetCalls.Add(bouquetIds);

            return Task.FromResult(Audios);
        }

        public Task<IReadOnlyList<PlaylistVodRow>> ListVodItemsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            BouquetCalls.Add(bouquetIds);

            return Task.FromResult(Vods);
        }

        public Task<IReadOnlyList<PlaylistSeriesRow>> ListSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            BouquetCalls.Add(bouquetIds);

            return Task.FromResult(Series);
        }

        public Task<IReadOnlyList<PlaylistEpisodeRow>> ListActiveEpisodesAsync(
            IReadOnlyCollection<Guid> seriesIds,
            CancellationToken cancellationToken = default)
        {
            SeriesCalls.Add(seriesIds);

            return Task.FromResult(Episodes);
        }
    }
}
