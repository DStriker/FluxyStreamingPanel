namespace Fluxy.Core.Epg.Outcomes
{
    /// <summary>
    /// What one refresh sweep did: how many sources it considered, fetched, refreshed and
    /// failed, how many programmes it stored, skipped and ignored, how many programme rows it
    /// pruned, and which sources failed at fetch, parse or persistence.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The summary is the sweep's record and the source of the manual reload's response
    /// (<c>AdminEpgReloadResponse</c>); it is not serialized directly. For a forced sweep every
    /// considered source is treated as due, so <see cref="SourcesDue"/> equals
    /// <see cref="SourcesConsidered"/>.
    /// </para>
    /// <para>
    /// Only programmes whose exact source-and-channel pair is configured on a video stream are
    /// stored; valid-channel programmes for unconfigured pairs are counted in
    /// <see cref="ProgrammesIgnored"/> for logs and tests only and never reach the HTTP response.
    /// <see cref="ProgrammesSkipped"/> counts invalid rows among the checked rows only.
    /// </para>
    /// <para>
    /// <see cref="FailedSources"/> carries one safe entry (source id, name and failure category)
    /// per source that failed at fetch, parse or persistence, in sweep/source-list order;
    /// <see cref="SourcesFailed"/> equals its count. Cleanup failures (stale prune, unused-channel
    /// cleanup and legacy raw-data clearing) are logged only and never appear here. The list is
    /// populated for scheduled and manual sweeps alike, while only the manual HTTP response
    /// exposes it.
    /// </para>
    /// </remarks>
    public sealed record EpgRefreshSummary
    {
        /// <summary>How many sources the sweep read.</summary>
        public required int SourcesConsidered { get; init; }

        /// <summary>
        /// How many sources the sweep treated as due to fetch: the due policy's answer, or every
        /// considered source for a forced sweep.
        /// </summary>
        public required int SourcesDue { get; init; }

        /// <summary>How many sources were fetched, parsed and persisted.</summary>
        public required int SourcesRefreshed { get; init; }

        /// <summary>
        /// How many sources failed at fetch, parse or persistence; equals the count of
        /// <see cref="FailedSources"/>.
        /// </summary>
        public required int SourcesFailed { get; init; }

        /// <summary>
        /// How many programme rows were stored across the refreshed sources; only programmes for
        /// configured source-and-channel pairs are stored.
        /// </summary>
        public required int ProgrammesStored { get; init; }

        /// <summary>
        /// How many checked programme elements were skipped as invalid across refreshed sources
        /// (including blank or overlong channel attributes); ignored rows are not counted here.
        /// </summary>
        public required int ProgrammesSkipped { get; init; }

        /// <summary>
        /// How many valid-channel programme elements were ignored across refreshed sources
        /// because their channel is not configured for that source. For logs and tests only;
        /// never serialized to the API response.
        /// </summary>
        public required int ProgrammesIgnored { get; init; }

        /// <summary>
        /// How many stale or unused-channel programme rows were deleted across every source;
        /// stale and unused cleanup counts are combined.
        /// </summary>
        public required int RowsPruned { get; init; }

        /// <summary>
        /// The sources that failed at fetch, parse or persistence, in sweep/source-list order.
        /// Cleanup failures are excluded and <see cref="SourcesFailed"/> equals this list's count.
        /// </summary>
        public required IReadOnlyList<EpgRefreshSourceFailure> FailedSources { get; init; }
    }
}
