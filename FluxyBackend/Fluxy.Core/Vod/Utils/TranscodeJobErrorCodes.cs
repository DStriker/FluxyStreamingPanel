namespace Fluxy.Core.Vod.Utils
{
    /// <summary>
    /// Safe error codes and generic messages exposed by a failed transcode job snapshot.
    /// </summary>
    /// <remarks>
    /// No source URL, local path, ffmpeg stderr or exception text ever travels on the wire;
    /// the job exposes these fixed codes and sentences instead.
    /// </remarks>
    public static class TranscodeJobErrorCodes
    {
        /// <summary>The source could not be downloaded or resolved to a readable file.</summary>
        public const string SourceUnavailable = "source_unavailable";

        /// <summary>FFmpeg exited non-zero or produced no output.</summary>
        public const string TranscodeFailed = "transcode_failed";

        /// <summary>The catalogue row changed or disappeared while the job ran.</summary>
        public const string SourceChanged = "source_changed";

        /// <summary>The configured ffmpeg executable was unavailable.</summary>
        public const string FfmpegUnavailable = "ffmpeg_unavailable";

        /// <summary>The job was cancelled by shutdown.</summary>
        public const string Cancelled = "cancelled";

        /// <summary>Generic message for <see cref="SourceUnavailable"/>.</summary>
        public const string SourceUnavailableMessage = "The source could not be read.";

        /// <summary>Generic message for <see cref="TranscodeFailed"/>.</summary>
        public const string TranscodeFailedMessage = "The video could not be transcoded.";

        /// <summary>Generic message for <see cref="SourceChanged"/>.</summary>
        public const string SourceChangedMessage = "The video changed while it was being transcoded.";

        /// <summary>Generic message for <see cref="FfmpegUnavailable"/>.</summary>
        public const string FfmpegUnavailableMessage = "The transcoder is not available.";

        /// <summary>Generic message for <see cref="Cancelled"/>.</summary>
        public const string CancelledMessage = "The transcode was cancelled.";

        /// <summary>The generic message paired with a safe error code.</summary>
        /// <param name="errorCode">One of the constants above.</param>
        public static string MessageFor(string errorCode) => errorCode switch
        {
            SourceUnavailable => SourceUnavailableMessage,
            TranscodeFailed => TranscodeFailedMessage,
            SourceChanged => SourceChangedMessage,
            FfmpegUnavailable => FfmpegUnavailableMessage,
            Cancelled => CancelledMessage,
            _ => TranscodeFailedMessage
        };
    }
}
