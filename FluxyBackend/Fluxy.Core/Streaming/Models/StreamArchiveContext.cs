namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// Context handed to the archive recording seam when a Permanent stream starts.
    /// </summary>
    /// <remarks>
    /// P3b registers a no-op implementation and creates no archive files or rows. The P3c
    /// recording hook replaces that implementation and receives the facts it needs here.
    /// </remarks>
    public sealed record StreamArchiveContext
    {
        /// <summary>Configured stream identifier.</summary>
        public required Guid StreamId { get; init; }

        /// <summary>Process identifier of the running worker.</summary>
        public required int Pid { get; init; }

        /// <summary>Selected source, or null for a stream without one.</summary>
        public string? Source { get; init; }

        /// <summary>Server-derived per-stream output directory.</summary>
        public required string OutputDirectory { get; init; }
    }
}
