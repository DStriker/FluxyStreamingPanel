using Fluxy.Core.Archive.Models;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Models;

namespace Fluxy.Core.Streaming.Repositories
{
    /// <summary>
    /// Resolves visible relay targets and records the active source the relay selected.
    /// </summary>
    public interface IStreamingRepository
    {
        /// <summary>
        /// Reads one target only when it is active and present in at least one effective bouquet.
        /// </summary>
        /// <param name="kind">Which content family is read.</param>
        /// <param name="id">Target identifier.</param>
        /// <param name="bouquetIds">Effective bouquet identifiers of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The visible target, or null when absent, inactive or outside the bouquets.</returns>
        Task<RelayTarget?> FindVisibleTargetAsync(
            RelayTargetKind kind,
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one archive-capable video stream only when it is Running, Permanent, has
        /// <c>ArchiveDays &gt; 0</c> and belongs to at least one effective bouquet.
        /// </summary>
        /// <param name="id">Video stream identifier.</param>
        /// <param name="bouquetIds">Effective bouquet identifiers of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The visible archive target, or null for foreign/hidden/inactive/non-archive rows.</returns>
        Task<ArchiveStreamTarget?> FindArchiveTargetAsync(
            Guid id,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Records the selected source on a video or audio stream only when the stored value
        /// differs.
        /// </summary>
        /// <param name="kind">Video or audio target kind.</param>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="activeSource">Source the relay selected.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>True when the stored value was rewritten.</returns>
        Task<bool> SetActiveSourceIfChangedAsync(
            RelayTargetKind kind,
            Guid streamId,
            string activeSource,
            CancellationToken cancellationToken = default);
    }
}
