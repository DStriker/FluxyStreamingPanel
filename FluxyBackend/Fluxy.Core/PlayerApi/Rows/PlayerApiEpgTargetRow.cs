namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one visible running video stream targeted by the EPG endpoints: its guide
    /// mapping and archive flag.
    /// </summary>
    public sealed record PlayerApiEpgTargetRow
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Configured guide source, or null when the stream has no EPG.</summary>
        public Guid? EpgSourceId { get; init; }

        /// <summary>Configured channel key, or null when the stream has no EPG.</summary>
        public string? EpgChannelKey { get; init; }

        /// <summary>Days of archive kept.</summary>
        public required int ArchiveDays { get; init; }
    }
}
