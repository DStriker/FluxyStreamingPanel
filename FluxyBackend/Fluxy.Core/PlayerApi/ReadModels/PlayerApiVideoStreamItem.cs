namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One visible running video stream in a Player API list.
    /// </summary>
    public sealed record PlayerApiVideoStreamItem
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Icon address, or null.</summary>
        public string? Logo { get; init; }

        /// <summary>Resolved XMLTV channel id when EPG is configured, otherwise null.</summary>
        public string? EpgChannelId { get; init; }

        /// <summary>Category the stream is filed under.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Whether the stream keeps an archive (<c>ArchiveDays &gt; 0</c>).</summary>
        public required bool HasArchive { get; init; }

        /// <summary>Days of archive kept; zero means none.</summary>
        public required int ArchiveDays { get; init; }

        /// <summary>Creation timestamp from the existing audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>Frozen lower-case wire name of the stream kind.</summary>
        public required string StreamType { get; init; }

        /// <summary>
        /// Whether the stream kind is a generated family member and the subscription's
        /// effective output formats allow HLS.
        /// </summary>
        public required bool HlsCapable { get; init; }
    }
}
