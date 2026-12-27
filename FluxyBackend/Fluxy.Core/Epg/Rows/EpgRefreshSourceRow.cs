namespace Fluxy.Core.Epg.Rows
{
    /// <summary>
    /// The fields one refresh sweep reads about a guide source, without any legacy raw guide.
    /// </summary>
    /// <remarks>
    /// The row carries only what the sweep needs to decide whether the source is due and to
    /// fetch it. The legacy raw guide column is deliberately absent: raw guide data is no longer
    /// written or read, and loading a legacy blob only to decide whether to fetch a new guide
    /// would make the listing cost more than the work it schedules.
    /// </remarks>
    public sealed record EpgRefreshSourceRow
    {
        /// <summary>Identifier of the source.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name, used in log messages and in the safe per-source failure list.</summary>
        public required string Name { get; init; }

        /// <summary>Absolute http(s) address the guide is fetched from.</summary>
        public required string Url { get; init; }

        /// <summary>How many days of programmes are kept for this source.</summary>
        public required int DaysKeep { get; init; }

        /// <summary>When the guide was last refreshed, or null when it never has been.</summary>
        public DateTimeOffset? LastEpgUpdatedAt { get; init; }
    }
}
