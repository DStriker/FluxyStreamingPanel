using Fluxy.Core.Content.Enums;
using Fluxy.Core.PlayerApi.Repositories;
using Fluxy.Core.PlayerApi.Rows;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// In-memory Player API repository for service tests: every query shape is configurable and
    /// the calls each method received are recorded.
    /// </summary>
    internal sealed class FakePlayerApiRepository : IPlayerApiRepository
    {
        public List<Guid> BouquetIds { get; set; } = [];

        public SubscriptionOutputFormat OutputFormats { get; set; } = SubscriptionOutputFormat.Hls;

        public int OutputFormatCalls { get; private set; }

        public int VideoCalls { get; private set; }

        public Guid? LastVideoCategory { get; private set; }

        public int AudioCalls { get; private set; }

        public Guid? LastAudioCategory { get; private set; }

        public ContentType? LastCategoryType { get; private set; }

        public PlayerApiPageRow<PlayerApiVideoStreamRow> VideoStreams { get; set; } =
            Empty<PlayerApiVideoStreamRow>();

        public PlayerApiPageRow<PlayerApiAudioStreamRow> AudioStreams { get; set; } =
            Empty<PlayerApiAudioStreamRow>();

        public PlayerApiPageRow<PlayerApiCategoryRow> Categories { get; set; } =
            Empty<PlayerApiCategoryRow>();

        public PlayerApiPageRow<PlayerApiVodListRow> Vods { get; set; } =
            Empty<PlayerApiVodListRow>();

        public PlayerApiPageRow<PlayerApiSeriesListRow> Series { get; set; } =
            Empty<PlayerApiSeriesListRow>();

        public PlayerApiVodInfoRow? VodInfo { get; set; }

        public PlayerApiSeriesInfoRow? SeriesInfo { get; set; }

        public IReadOnlyList<PlayerApiEpisodeRow> Episodes { get; set; } = [];

        public PlayerApiEpgTargetRow? EpgTarget { get; set; }

        public IReadOnlyList<PlayerApiProgrammeRow> Programmes { get; set; } = [];

        public int ActiveConnections { get; set; }

        public int VodInfoCalls { get; private set; }

        public int SeriesInfoCalls { get; private set; }

        public int EpgTargetCalls { get; private set; }

        public int ProgrammeCalls { get; private set; }

        public Task<IReadOnlyList<Guid>> GetEffectiveBouquetIdsAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>(BouquetIds);

        public Task<SubscriptionOutputFormat> GetEffectiveOutputFormatsAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
        {
            OutputFormatCalls++;

            return Task.FromResult(OutputFormats);
        }

        public Task<PlayerApiPageRow<PlayerApiVideoStreamRow>> GetVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            VideoCalls++;
            LastVideoCategory = categoryId;

            return Task.FromResult(VideoStreams);
        }

        public Task<PlayerApiPageRow<PlayerApiAudioStreamRow>> GetAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            AudioCalls++;
            LastAudioCategory = categoryId;

            return Task.FromResult(AudioStreams);
        }

        public Task<PlayerApiPageRow<PlayerApiCategoryRow>> GetCategoriesAsync(
            ContentType type,
            IReadOnlyCollection<Guid> bouquetIds,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
        {
            LastCategoryType = type;

            return Task.FromResult(Categories);
        }

        public Task<PlayerApiPageRow<PlayerApiVodListRow>> GetVodsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Vods);

        public Task<PlayerApiPageRow<PlayerApiSeriesListRow>> GetSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Series);

        public Task<PlayerApiVodInfoRow?> GetVodInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            VodInfoCalls++;

            return Task.FromResult(VodInfo);
        }

        public Task<PlayerApiSeriesInfoRow?> GetSeriesInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            SeriesInfoCalls++;

            return Task.FromResult(SeriesInfo);
        }

        public Task<IReadOnlyList<PlayerApiEpisodeRow>> ListActiveEpisodesAsync(
            Guid seriesId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Episodes);

        public Task<PlayerApiEpgTargetRow?> GetVisibleRunningVideoStreamAsync(
            Guid videoStreamId,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default)
        {
            EpgTargetCalls++;

            return Task.FromResult(EpgTarget);
        }

        public Task<IReadOnlyList<PlayerApiProgrammeRow>> ListProgrammesAsync(
            Guid sourceId,
            string channelKey,
            CancellationToken cancellationToken = default)
        {
            ProgrammeCalls++;

            return Task.FromResult(Programmes);
        }

        public Task<int> CountActiveConnectionsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ActiveConnections);

        private static PlayerApiPageRow<T> Empty<T>()
            => new()
            {
                Items = [],
                Total = 0
            };
    }
}
