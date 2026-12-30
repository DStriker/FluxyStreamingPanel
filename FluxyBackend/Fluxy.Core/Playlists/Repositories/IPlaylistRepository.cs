using Fluxy.Core.Playlists.Rows;

namespace Fluxy.Core.Playlists.Repositories
{
    /// <summary>
    /// Reads the active, bouquet-scoped content a playlist document is built from.
    /// </summary>
    /// <remarks>
    /// Every read is untracked and filtered to the subscription's effective bouquet ids and to
    /// the visible states (streams <c>Running</c>; VOD, series and episodes <c>Active</c>). Each
    /// kind is read in its bouquet traversal order: bouquet position, junction position, content
    /// identifier. Subscription access facts and effective bouquets come from the shared
    /// subscription repository, not from this one.
    /// </remarks>
    public interface IPlaylistRepository
    {
        /// <summary>Reads the running video streams held by the given bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet identifiers to include.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PlaylistVideoStreamRow>> ListVideoStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the running audio streams held by the given bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet identifiers to include.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PlaylistAudioStreamRow>> ListAudioStreamsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the active on-demand items held by the given bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet identifiers to include.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PlaylistVodRow>> ListVodItemsAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the active series held by the given bouquets.</summary>
        /// <param name="bouquetIds">Effective bouquet identifiers to include.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PlaylistSeriesRow>> ListSeriesAsync(
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>Reads the active episodes of the given series, season and episode ordered.</summary>
        /// <param name="seriesIds">Series identifiers whose episodes are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<PlaylistEpisodeRow>> ListActiveEpisodesAsync(
            IReadOnlyCollection<Guid> seriesIds,
            CancellationToken cancellationToken = default);
    }
}
