using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The result of probing the configured ffmpeg executable.
    /// </summary>
    public sealed record FfmpegAvailability
    {
        /// <summary>Whether the executable answered with the required exact version.</summary>
        public required bool Available { get; init; }

        /// <summary>Why the probe refused the executable, or <see cref="FfmpegAvailabilityReason.None"/>.</summary>
        public required FfmpegAvailabilityReason Reason { get; init; }

        /// <summary>Version token read from the first line, when one could be read.</summary>
        public string? DetectedVersion { get; init; }

        /// <summary>The executable answered with the required version.</summary>
        public static FfmpegAvailability Ok(string detectedVersion) => new()
        {
            Available = true,
            Reason = FfmpegAvailabilityReason.None,
            DetectedVersion = detectedVersion
        };

        /// <summary>The executable is missing or could not be started.</summary>
        public static FfmpegAvailability Missing() => new()
        {
            Available = false,
            Reason = FfmpegAvailabilityReason.Missing
        };

        /// <summary>The executable reported another version.</summary>
        public static FfmpegAvailability VersionMismatch(string? detectedVersion) => new()
        {
            Available = false,
            Reason = FfmpegAvailabilityReason.VersionMismatch,
            DetectedVersion = detectedVersion
        };

        /// <summary>The probe timed out or failed before it could read a version.</summary>
        public static FfmpegAvailability ProbeFailed() => new()
        {
            Available = false,
            Reason = FfmpegAvailabilityReason.ProbeFailed
        };
    }
}
