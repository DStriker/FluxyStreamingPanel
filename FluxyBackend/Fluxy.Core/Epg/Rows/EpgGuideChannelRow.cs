namespace Fluxy.Core.Epg.Rows
{
    /// <summary>
    /// One configured stream that reads its schedule from a guide source, as the public guide
    /// builder needs it.
    /// </summary>
    /// <remarks>
    /// One row is one configured video stream: the same channel key can appear on more than one
    /// stream, and the same source can serve several keys. Grouping and sorting happen in the
    /// service and writer so the database does not have to decide an ordinal order.
    /// </remarks>
    public sealed record EpgGuideChannelRow
    {
        /// <summary>Guide source the stream reads its schedule from.</summary>
        public required Guid SourceId { get; init; }

        /// <summary>Channel key inside that guide, non-blank.</summary>
        public required string ChannelKey { get; init; }

        /// <summary>Display name of the stream.</summary>
        public required string StreamName { get; init; }

        /// <summary>Address of the stream's icon, or null when the stream carries none.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>
        /// When the stream's guide source was last refreshed, or null when it never has been.
        /// Part of the guide fingerprint so a successful refresh invalidates the cache.
        /// </summary>
        public DateTimeOffset? SourceLastEpgUpdatedAt { get; init; }
    }
}
