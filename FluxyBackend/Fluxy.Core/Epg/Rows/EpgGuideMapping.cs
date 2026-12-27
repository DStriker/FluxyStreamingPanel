namespace Fluxy.Core.Epg.Rows
{
    /// <summary>
    /// One exact source-and-channel pair whose programmes belong in the public guide.
    /// </summary>
    /// <remarks>
    /// A channel key alone is not a mapping: two guide sources may file different schedules
    /// under the same key. Programmes are therefore selected by the pair, never by the key
    /// alone.
    /// </remarks>
    public sealed record EpgGuideMapping
    {
        /// <summary>Guide source the channel belongs to.</summary>
        public required Guid SourceId { get; init; }

        /// <summary>Channel key inside that guide.</summary>
        public required string ChannelId { get; init; }
    }
}
