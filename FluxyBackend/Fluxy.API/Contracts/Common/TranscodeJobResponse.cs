using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.ReadModels;

namespace Fluxy.API.Contracts.Common
{
    /// <summary>
    /// The latest in-memory transcode job snapshot carried by item/episode availability reads.
    /// </summary>
    public sealed record TranscodeJobResponse
    {
        /// <summary>Lifecycle state: <c>running</c>, <c>succeeded</c> or <c>failed</c>.</summary>
        public required string State { get; init; }

        /// <summary>Requested container format name.</summary>
        public required string Format { get; init; }

        /// <summary>When the job started.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>When the job ended, or null while running.</summary>
        public DateTimeOffset? FinishedAt { get; init; }

        /// <summary>Safe error code when failed, otherwise null.</summary>
        public string? ErrorCode { get; init; }

        /// <summary>Generic message when failed, otherwise null.</summary>
        public string? Message { get; init; }

        /// <summary>Maps one Core job snapshot to the shared API contract, or null.</summary>
        /// <param name="job">Latest job snapshot, or null.</param>
        public static TranscodeJobResponse? From(VodTranscodeJob? job)
        {
            if (job is null)
            {
                return null;
            }

            return new TranscodeJobResponse
            {
                State = job.State switch
                {
                    TranscodeJobState.Running => "running",
                    TranscodeJobState.Succeeded => "succeeded",
                    TranscodeJobState.Failed => "failed",
                    _ => throw new ArgumentOutOfRangeException(
                        nameof(job),
                        job.State,
                        "Unknown transcode job state.")
                },
                Format = job.Format.ToString(),
                StartedAt = job.StartedAt,
                FinishedAt = job.FinishedAt,
                ErrorCode = job.ErrorCode,
                Message = job.Message
            };
        }
    }
}
