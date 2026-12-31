namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The server-built description one managed ffmpeg process is started with.
    /// </summary>
    /// <remarks>
    /// Every element of <see cref="Arguments"/> is passed through
    /// <c>ProcessStartInfo.ArgumentList</c>; no shell parses the list. The
    /// <see cref="OutputMarker"/> is the unique directory this child writes (a per-stream output
    /// directory or a transcode temp directory) and is what startup reconciliation requires in
    /// the process command line before treating a persisted PID as managed.
    /// </remarks>
    public sealed record StreamProcessSpec
    {
        /// <summary>Complete argument list, each element one argv entry.</summary>
        public required IReadOnlyList<string> Arguments { get; init; }

        /// <summary>Working directory the child runs in.</summary>
        public required string WorkingDirectory { get; init; }

        /// <summary>Unique output directory/marker identifying the managed child.</summary>
        public required string OutputMarker { get; init; }
    }
}
