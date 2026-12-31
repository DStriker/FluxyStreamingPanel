using Fluxy.Core.Vod.Enums;

namespace Fluxy.Core.Vod.ReadModels
{
    /// <summary>
    /// The latest in-memory transcode job snapshot of one VOD item or episode.
    /// </summary>
    /// <remarks>
    /// P3b keeps no job table: the snapshot lives for the process lifetime in the single-node
    /// coordinator. Error fields carry safe codes and generic sentences only.
    /// </remarks>
    public sealed record VodTranscodeJob
    {
        /// <summary>Running, succeeded or failed.</summary>
        public required TranscodeJobState State { get; init; }

        /// <summary>Container the job was asked for.</summary>
        public required VodTranscodeFormat Format { get; init; }

        /// <summary>When the job started.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>When the job ended, or null while running.</summary>
        public DateTimeOffset? FinishedAt { get; init; }

        /// <summary>Safe error code when failed, otherwise null.</summary>
        public string? ErrorCode { get; init; }

        /// <summary>Generic message when failed, otherwise null.</summary>
        public string? Message { get; init; }
    }
}
