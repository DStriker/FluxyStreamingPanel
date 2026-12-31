namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// The derived, containment-checked paths of one archive recording file.
    /// </summary>
    public sealed record ArchiveRecordingPaths
    {
        /// <summary>Absolute path of the media file.</summary>
        public required string MediaPath { get; init; }

        /// <summary>Absolute path of the sidecar manifest.</summary>
        public required string ManifestPath { get; init; }
    }
}
