using Fluxy.Core.Archive.Models;

namespace Fluxy.Core.Archive.Repositories
{
    /// <summary>
    /// Persistence of the durable archive index: active inserts, idempotent finalization,
    /// overlap coverage reads, recovery/retention reads and deletes.
    /// </summary>
    /// <remarks>
    /// Writes stage rows and leave the save to the caller through <c>IUnitOfWork</c>. Deletes
    /// are immediate cleanup statements and are not rolled back by the unit of work; callers
    /// delete the row before its media file so a deleted row never points at a served path.
    /// </remarks>
    public interface IArchiveRecordingRepository
    {
        /// <summary>Stages a new active (or already finalized) archive recording row.</summary>
        /// <param name="recording">Row values to stage.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task AddAsync(ArchiveRecording recording, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages the final end instant and committed byte size of an active recording.
        /// </summary>
        /// <param name="id">Recording identifier.</param>
        /// <param name="endedAt">Actual end instant of the last committed chunk.</param>
        /// <param name="sizeBytes">Committed byte total.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// True when a live row was updated; false when the row is missing or already finalized
        /// (the call is idempotent and never rewrites a finalized row).
        /// </returns>
        Task<bool> FinalizeAsync(
            Guid id,
            DateTimeOffset endedAt,
            long sizeBytes,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Lists completed rows of one stream overlapping <c>[start, end)</c>, ordered by
        /// <c>started_at</c> then <c>id</c>.
        /// </summary>
        /// <param name="streamId">Stream whose rows are read.</param>
        /// <param name="start">Exclusive lower window bound matched against <c>ended_at</c>.</param>
        /// <param name="end">Exclusive upper window bound matched against <c>started_at</c>.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(
            Guid streamId,
            DateTimeOffset start,
            DateTimeOffset end,
            CancellationToken cancellationToken = default);

        /// <summary>Lists every active (<c>ended_at IS NULL</c>) row for startup recovery.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(
            CancellationToken cancellationToken = default);

        /// <summary>Lists every archive row, active and completed, for retention and orphans.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(
            CancellationToken cancellationToken = default);

        /// <summary>Lists every recording identifier referenced by a row of one stream.</summary>
        /// <param name="streamId">Stream whose referenced identifiers are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(
            Guid streamId,
            CancellationToken cancellationToken = default);

        /// <summary>Immediately deletes one archive row.</summary>
        /// <param name="id">Recording identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>True when a row was deleted.</returns>
        Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>Immediately deletes every archive row of one stream, optionally only completed rows.</summary>
        /// <param name="streamId">Stream whose rows are deleted.</param>
        /// <param name="completedOnly">True to keep active rows.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>How many rows were deleted.</returns>
        Task<int> DeleteForStreamAsync(
            Guid streamId,
            bool completedOnly,
            CancellationToken cancellationToken = default);
    }
}
