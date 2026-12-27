namespace Fluxy.API.Contracts.Epg
{
    /// <summary>
    /// The answer of a manual programme guide refresh: aggregate counts plus the safe per-source
    /// failure list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Counts and safe failure facts only: the response names a failed source by id, stored name
    /// and stable category code, and never carries an address, raw guide data, exception text,
    /// the target's resolved address or HTTP details. The JSON property names are camelCase by
    /// the serializer default, and <c>sourcesDue</c> is deliberately absent. Valid-channel
    /// programmes ignored for unconfigured channels are counted only in logs and tests, never on
    /// the wire.
    /// </para>
    /// <para>
    /// <see cref="FailedSources"/> is always present on a completed 200 - an empty list when the
    /// sweep is clean or there are no sources - and its count equals <see cref="SourcesFailed"/>.
    /// Only fetch, parse and persistence failures appear; stale prune, unused-channel cleanup
    /// and legacy raw-data clearing failures are logged only.
    /// </para>
    /// </remarks>
    public sealed record AdminEpgReloadResponse
    {
        /// <summary>Machine readable outcome: <c>epg_reload_completed</c>.</summary>
        public required string Code { get; init; }

        /// <summary>Human readable fallback, in English.</summary>
        public required string Message { get; init; }

        /// <summary>How many sources the sweep read.</summary>
        public required int SourcesConsidered { get; init; }

        /// <summary>How many sources were fetched, parsed and persisted.</summary>
        public required int SourcesRefreshed { get; init; }

        /// <summary>How many sources failed at fetch, parse or persistence.</summary>
        public required int SourcesFailed { get; init; }

        /// <summary>
        /// How many programme rows were stored across the refreshed sources; only programmes for
        /// configured service channels are kept.
        /// </summary>
        public required int ProgrammesStored { get; init; }

        /// <summary>
        /// How many checked programme elements were skipped as invalid across refreshed sources;
        /// ignored rows are not counted here.
        /// </summary>
        public required int ProgrammesSkipped { get; init; }

        /// <summary>
        /// How many stale or unused-channel programme rows were deleted across every source;
        /// stale prune and unused-channel cleanup counts are combined.
        /// </summary>
        public required int RowsPruned { get; init; }

        /// <summary>
        /// The sources that failed at fetch, parse or persistence, in sweep/source-list order.
        /// Always present on a completed 200; its count equals <see cref="SourcesFailed"/>;
        /// cleanup failures are excluded and logged only.
        /// </summary>
        public required IReadOnlyList<AdminEpgReloadFailureResponse> FailedSources { get; init; }
    }
}
