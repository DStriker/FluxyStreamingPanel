using Fluxy.Core.Content.Enums;
using Fluxy.Core.Portal.Rows;

namespace Fluxy.Core.Portal.Repositories
{
    /// <summary>
    /// Content reads the portal protocol needs: effective bouquets, visible categories and the
    /// safe projections of visible running/active content and programme guide rows.
    /// </summary>
    /// <remarks>
    /// Visibility follows the same rules as the public Player API: effective bouquets (plan
    /// bouquets when a plan is attached, else the subscription's own), video streams
    /// <c>Running</c>, VOD <c>Active</c>, and episodes <c>Active</c> under an <c>Active</c> series.
    /// No projection exposes a source or other admin field.
    /// </remarks>
    public interface IPortalContentRepository
    {
        /// <summary>Reads the effective bouquet ids of one subscription.</summary>
        /// <param name="subscriptionId">Subscription identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<Guid>> GetEffectiveBouquetIdsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every category of one content type, ordered by name then id.</summary>
        /// <param name="type">Content type.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalCategoryRow>> ListCategoriesAsync(
            ContentType type,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every visible running video stream in the effective bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalVideoStreamRow>> ListVisibleVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one visible running video stream, or null.</summary>
        /// <param name="id">Stream identifier.</param>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalVideoStreamRow?> GetVisibleVideoStreamAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every visible active on-demand item in the effective bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalVodRow>> ListVisibleVodAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one visible active on-demand item, or null.</summary>
        /// <param name="id">Item identifier.</param>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalVodRow?> GetVisibleVodAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every visible active series in the effective bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalSeriesRow>> ListVisibleSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one visible active series, or null.</summary>
        /// <param name="id">Series identifier.</param>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalSeriesRow?> GetVisibleSeriesAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Lists every active episode of one series that is itself active and visible in the
        /// effective bouquets. Returns empty for an invisible or inactive series.
        /// </summary>
        /// <param name="seriesId">Series identifier.</param>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalEpisodeRow>> ListVisibleEpisodesAsync(
            Guid seriesId,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one active episode whose series is active and visible in the effective bouquets,
        /// or null.
        /// </summary>
        /// <param name="id">Episode identifier.</param>
        /// <param name="bouquetIds">Effective bouquet ids.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalEpisodeRow?> GetVisibleEpisodeAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every stored programme row of one exact source-and-channel-key pair.</summary>
        /// <param name="sourceId">Guide source identifier.</param>
        /// <param name="channelKey">Raw channel key inside the guide.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PortalProgrammeRow>> ListProgrammesAsync(
            Guid sourceId,
            string channelKey,
            CancellationToken cancellationToken = default);
    }
}
