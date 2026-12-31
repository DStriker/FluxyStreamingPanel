using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Transcoding.Models;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The generated-stream plan captured at start/restart time.
    /// </summary>
    /// <remarks>
    /// The plan holds the ordered sources a Permanent stream tries, or the ordered entries of
    /// one playlist concat list, plus the stream's transcoding profile. It is captured once per
    /// start/restart so later admin edits take effect only on the next lifecycle operation.
    /// </remarks>
    public sealed record GeneratedStreamPlan
    {
        /// <summary>Stream kind the plan was built for.</summary>
        public required VideoStreamType Type { get; init; }

        /// <summary>Whether the plan is a single looping concat playlist process.</summary>
        public required bool IsPlaylist { get; init; }

        /// <summary>Ordered scheme-validated sources for a Permanent stream.</summary>
        public IReadOnlyList<string> Sources { get; init; } = [];

        /// <summary>Ordered resolved entries of the playlist concat list.</summary>
        public IReadOnlyList<string> PlaylistEntries { get; init; } = [];

        /// <summary>Transcoding profile applied to the stream, or null for no profile flags.</summary>
        public TranscodingProfile? Profile { get; init; }
    }
}
