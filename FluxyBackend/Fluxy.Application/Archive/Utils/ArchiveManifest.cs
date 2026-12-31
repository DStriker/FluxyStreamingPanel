using Fluxy.Core.Archive.Models;

namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// The immutable sidecar manifest of one archive recording file: the version, owning
    /// identifiers and the ordered committed chunk time-to-byte map.
    /// </summary>
    public sealed record ArchiveManifest
    {
        /// <summary>Manifest format version; only 1 is valid.</summary>
        public int Version { get; init; } = 1;

        /// <summary>Recording row identifier the manifest belongs to.</summary>
        public Guid RecordingId { get; init; }

        /// <summary>Stream identifier the recording belongs to.</summary>
        public Guid StreamId { get; init; }

        /// <summary>Committed chunks in media order.</summary>
        public ArchiveChunk[] Chunks { get; init; } = [];
    }
}
