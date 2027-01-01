using Fluxy.Core.Content.Enums;
using Fluxy.Core.PlayerApi.Rows;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.PlayerApi.Repositories
{
    /// <summary>
    /// Subscription-scoped reads behind the public Player API.
    /// </summary>
    /// <remarks>
    /// Every content read takes the subscription's effective bouquet ids, keeps only active
    /// content, counts under the same predicate before paging and orders deterministically.
    /// Content visible through several bouquets is returned once; all reads are untracked and
    /// project only the fields the public contracts allow.
    /// </remarks>
    public interface IPlayerApiRepository
    {
        /// <summary>
        /// Resolves the subscription's effective bouquets: the attached plan's when it has one,
        /// otherwise its own stored bouquet set.
        /// </summary>
        /// <param name="playlistId">Exact stored playlist id.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<Guid>> GetEffectiveBouquetIdsAsync(string playlistId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves the subscription's effective output formats: the attached plan's formats
        /// when it has one, otherwise its own stored set.
        /// </summary>
        /// <param name="playlistId">Exact stored playlist id.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<SubscriptionOutputFormat> GetEffectiveOutputFormatsAsync(
            string playlistId,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one page of visible running video streams, optionally within a category.</summary>
        Task<PlayerApiPageRow<PlayerApiVideoStreamRow>> GetVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one page of visible running audio streams, optionally within a category.</summary>
        Task<PlayerApiPageRow<PlayerApiAudioStreamRow>> GetAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one page of categories of the named content type that hold at least one visible
        /// active item.
        /// </summary>
        Task<PlayerApiPageRow<PlayerApiCategoryRow>> GetCategoriesAsync(
            ContentType type,
            IReadOnlyCollection<Guid> bouquetIds,
            int page,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one page of visible active on-demand items, optionally within a category.</summary>
        Task<PlayerApiPageRow<PlayerApiVodListRow>> GetVodsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one page of visible active series, optionally within a category.</summary>
        Task<PlayerApiPageRow<PlayerApiSeriesListRow>> GetSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            Guid? categoryId,
            int page,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one visible active on-demand item's detail, or null when unavailable.</summary>
        Task<PlayerApiVodInfoRow?> GetVodInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one visible active series' detail metadata, or null when unavailable.</summary>
        Task<PlayerApiSeriesInfoRow?> GetSeriesInfoAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the active episodes of one series ordered season, episode, identifier.</summary>
        Task<IReadOnlyList<PlayerApiEpisodeRow>> ListActiveEpisodesAsync(
            Guid seriesId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one visible running video stream as an EPG target, or null when it is not
        /// visible or not running.
        /// </summary>
        Task<PlayerApiEpgTargetRow?> GetVisibleRunningVideoStreamAsync(
            Guid videoStreamId,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads every stored programme row of one exact guide source and channel key pair,
        /// ordered start time then identifier.
        /// </summary>
        Task<IReadOnlyList<PlayerApiProgrammeRow>> ListProgrammesAsync(
            Guid sourceId,
            string channelKey,
            CancellationToken cancellationToken = default);

        /// <summary>Counts connection-log rows of the subscription with <c>ended_at IS NULL</c>.</summary>
        Task<int> CountActiveConnectionsAsync(Guid subscriptionId, CancellationToken cancellationToken = default);
    }
}
