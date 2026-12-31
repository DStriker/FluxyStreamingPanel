namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// Why the configured ffmpeg executable was accepted or refused.
    /// </summary>
    public enum FfmpegAvailabilityReason
    {
        /// <summary>The executable answered with the required version.</summary>
        None = 0,

        /// <summary>The configured executable does not exist or could not be started.</summary>
        Missing = 1,

        /// <summary>The executable started but reported a different version.</summary>
        VersionMismatch = 2,

        /// <summary>The probe failed or timed out before a version line was read.</summary>
        ProbeFailed = 3
    }
}
