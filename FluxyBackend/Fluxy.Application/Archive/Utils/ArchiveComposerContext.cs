namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// The server-derived run facts the composer commits chunks for.
    /// </summary>
    public sealed record ArchiveComposerContext
    {
        /// <summary>Stream whose archive is being recorded.</summary>
        public required Guid StreamId { get; init; }

        /// <summary>Absolute per-run ingest directory holding the segment CSV and chunks.</summary>
        public required string IngestDirectory { get; init; }

        /// <summary>UTC instant the recorder process was started at.</summary>
        public required DateTimeOffset RecorderStartedAtUtc { get; init; }
    }
}
