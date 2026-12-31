namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The result of acquiring one transcode source.
    /// </summary>
    public sealed record TranscodeSourceAcquisition
    {
        /// <summary>Whether an input path is ready for ffmpeg.</summary>
        public required bool Succeeded { get; init; }

        /// <summary>Local file or downloaded temp file ffmpeg reads, when acquired.</summary>
        public string? InputPath { get; init; }

        /// <summary>Safe error code when acquisition failed (never a path or URL).</summary>
        public string? FailureCode { get; init; }

        /// <summary>A usable input path was acquired.</summary>
        public static TranscodeSourceAcquisition Ok(string inputPath) => new()
        {
            Succeeded = true,
            InputPath = inputPath
        };

        /// <summary>Acquisition failed with a safe error code.</summary>
        public static TranscodeSourceAcquisition Failed(string failureCode) => new()
        {
            Succeeded = false,
            FailureCode = failureCode
        };
    }
}
