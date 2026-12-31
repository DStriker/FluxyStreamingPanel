using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Rows;

namespace Fluxy.Core.Epg.Repositories
{
    /// <summary>
    /// Persistence of the guide refresher and the reads the public guide needs: refresh targets,
    /// transactional snapshot replacement, stale and unused-channel pruning, clearing legacy raw
    /// guide data, configured channel rows, exact programme matches and the playlist access facts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a contract of its own rather than extra methods on <c>IEpgSourceRepository</c>:
    /// the admin side of the guide source owns operator fields, while every method here belongs
    /// to the updater or the public guide read. Keeping them apart means a fake of the admin
    /// source contract is not forced to widen for a feature it does not serve.
    /// </para>
    /// <para>
    /// Writes stage rows and leave the save to the caller: <see cref="ReplaceForSourceAsync"/>
    /// must be wrapped in <c>IUnitOfWork.ExecuteInTransactionAsync</c> together with one
    /// <c>SaveChangesAsync</c>, while <see cref="PruneAsync"/>, <see cref="PruneUnusedAsync"/>
    /// and <see cref="ClearRawDataAsync"/> are immediate operations that cannot be rolled back
    /// and change no source timestamps.
    /// </para>
    /// </remarks>
    public interface IEpgDataRepository
    {
        /// <summary>
        /// Reads every guide source as a refresh target without any guide payload.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Replaces exactly one source's programme rows with the supplied used-channel snapshot,
        /// clears the source's legacy raw guide and updates its refresh moment.
        /// </summary>
        /// <param name="sourceId">Identifier of the source whose snapshot is replaced.</param>
        /// <param name="programmes">Programmes of the new snapshot; empty clears the source's rows.</param>
        /// <param name="refreshedAt">Sweep instant written to <c>last_epg_updated_at</c>.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The caller must wrap this call and <c>IUnitOfWork.SaveChangesAsync</c> in
        /// <c>IUnitOfWork.ExecuteInTransactionAsync</c>. Inside that transaction the method
        /// deletes the source's existing <c>epg_data</c> rows, stages all
        /// <paramref name="programmes"/>, sets the tracked source row's legacy <c>raw_data</c> to
        /// null and writes the refresh moment, and does not save. The raw XML is never stored.
        /// It throws when the source row no longer exists, so the transaction rolls back and the
        /// previous rows, legacy raw data and timestamp stay intact.
        /// </remarks>
        Task ReplaceForSourceAsync(
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes the source's programme rows whose end moment is strictly before
        /// <paramref name="cutoff"/>.
        /// </summary>
        /// <param name="sourceId">Identifier of the source to prune.</param>
        /// <param name="cutoff">Exclusive upper bound on <c>end_date</c>.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>How many rows were deleted.</returns>
        /// <remarks>
        /// This is an immediate <c>ExecuteDelete</c>: it runs at once, needs no
        /// <c>SaveChanges</c>, is not rolled back by <c>IUnitOfWork</c> outside a transaction, and
        /// never changes the source's <c>last_epg_updated_at</c>.
        /// </remarks>
        Task<int> PruneAsync(
            Guid sourceId,
            DateTimeOffset cutoff,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes the source's programme rows whose exact source-and-channel pair is not
        /// configured on any video stream.
        /// </summary>
        /// <param name="sourceId">Identifier of the source to clean up.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>How many rows were deleted.</returns>
        /// <remarks>
        /// This is an immediate <c>ExecuteDelete</c> with an exact-pair anti-join: a configured
        /// stream matches only when its <c>epg_source_id</c> equals <paramref name="sourceId"/> and
        /// its non-blank <c>epg_channel_key</c> equals the stored channel id. The same key under a
        /// different source never keeps a row here. It needs no <c>SaveChanges</c>, is not rolled
        /// back by <c>IUnitOfWork</c> outside a transaction, and changes neither the source's
        /// <c>last_epg_updated_at</c> nor its audit stamp.
        /// </remarks>
        Task<int> PruneUnusedAsync(
            Guid sourceId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Clears the source's legacy <c>raw_data</c> column when it still holds a value.
        /// </summary>
        /// <param name="sourceId">Identifier of the source whose raw guide is cleared.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>What number of source rows were affected: 0 when already null or absent, 1 otherwise.</returns>
        /// <remarks>
        /// This is an immediate <c>ExecuteUpdate</c> that bypasses <c>SaveChanges</c> and the
        /// audit hook, so it changes neither <c>updated_at</c> nor <c>last_epg_updated_at</c>.
        /// The raw XML is no longer written or read; this only removes legacy stored payloads.
        /// </remarks>
        Task<int> ClearRawDataAsync(
            Guid sourceId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one row per configured video stream that names a guide source and a non-blank
        /// channel key, regardless of stream status or bouquet membership.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the programme rows matching the exact source-and-channel pairs, never widening
        /// a pair to the same channel key from a non-selected source.
        /// </summary>
        /// <param name="mappings">Exact source-and-channel pairs wanted.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Rows for the selected pairs; empty without a query when no pair is selected.</returns>
        Task<IReadOnlyList<EpgData>> ListProgrammesAsync(
            IReadOnlyCollection<EpgGuideMapping> mappings,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the stored facts of the subscription carrying the exact playlist id.
        /// </summary>
        /// <param name="playlistId">Playlist identifier already validated by the caller.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The facts, or null when no subscription carries the playlist id.</returns>
        Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(
            string playlistId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds the programme of one exact source-and-channel pair containing the instant:
        /// <c>start_date &lt;= instant &lt; end_date</c>, deterministic latest-start then lowest-id
        /// tie-break. Never widens to the same channel key on another source.
        /// </summary>
        /// <param name="sourceId">Guide source identifier.</param>
        /// <param name="channelKey">Raw channel key inside that source's guide.</param>
        /// <param name="instant">Instant the programme must contain.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The matching programme, or null when the guide has a gap.</returns>
        Task<EpgData?> FindProgrammeAtAsync(
            Guid sourceId,
            string channelKey,
            DateTimeOffset instant,
            CancellationToken cancellationToken = default);
    }
}
