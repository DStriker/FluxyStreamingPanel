using Fluxy.API.Contracts.Common;

namespace Fluxy.API.Contracts.Series
{
    /// <summary>
    /// Whether this installation can transcode episodes, the formats the menu offers and the
    /// latest job snapshot of one episode when one was named.
    /// </summary>
    public sealed record AdminEpisodeTranscodeAvailabilityResponse
    {
        /// <summary>Whether a transcoder is configured.</summary>
        public required bool Available { get; init; }

        /// <summary>Format names, in the order the menu draws them.</summary>
        public required IReadOnlyList<string> Formats { get; init; }

        /// <summary>Latest job snapshot for the named episode, or null.</summary>
        public TranscodeJobResponse? Job { get; init; }
    }
}
