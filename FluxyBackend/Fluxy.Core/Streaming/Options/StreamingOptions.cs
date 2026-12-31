namespace Fluxy.Core.Streaming.Options
{
    /// <summary>
    /// Deployment configuration of the local ffmpeg streaming and transcoding foundation.
    /// </summary>
    /// <remarks>
    /// Bound from the <c>Streaming</c> configuration section. <see cref="OutputRoot"/> is
    /// resolved against the API content root by <c>Program.cs</c> before any service reads it,
    /// the same way <c>Backups:Directory</c> is resolved. <see cref="FfmpegVersion"/> is a code
    /// constant rather than a deployable setting: P3b supports the approved FFmpeg 9.1 release
    /// and nothing else.
    /// </remarks>
    public sealed class StreamingOptions
    {
        /// <summary>Configuration section these values are bound from.</summary>
        public const string SectionName = "Streaming";

        /// <summary>The exact ffmpeg version this installation accepts.</summary>
        public const string FfmpegVersion = "9.1";

        /// <summary>Absolute path or executable name resolved through PATH; never downloaded or installed.</summary>
        public string FfmpegPath { get; set; } = "ffmpeg";

        /// <summary>Root for generated stream packages and transcode output; absolute once wired.</summary>
        public string OutputRoot { get; set; } = "streaming";

        /// <summary>Target HLS segment duration in seconds.</summary>
        public int HlsSegmentSeconds { get; set; } = 4;

        /// <summary>How many segments the HLS playlist keeps listed.</summary>
        public int HlsListSize { get; set; } = 10;

        /// <summary>How long a public request waits for the first complete generated segment.</summary>
        public int OutputReadyTimeoutSeconds { get; set; } = 10;

        /// <summary>How long an HLS session may stay idle before the sweeper ends it.</summary>
        public int HlsSessionIdleSeconds { get; set; } = 30;

        /// <summary>How often the HLS session sweeper runs.</summary>
        public int HlsSweepSeconds { get; set; } = 5;

        /// <summary>How long the <c>-version</c> probe may take.</summary>
        public int FfmpegProbeTimeoutSeconds { get; set; } = 5;

        /// <summary>Base delay after a full Permanent pass found no working source.</summary>
        public int AttemptBackoffMilliseconds { get; set; } = 2000;

        /// <summary>Base delay before a playlist process/loop restarts.</summary>
        public int RestartBackoffMilliseconds { get; set; } = 5000;

        /// <summary>Ceiling of the exponential backoff.</summary>
        public int MaxBackoffMilliseconds { get; set; } = 30000;

        /// <summary>Grace period before a child process tree is killed.</summary>
        public int StopGraceSeconds { get; set; } = 5;

        /// <summary>Target segment duration of one archive ingest chunk in seconds.</summary>
        public int ArchiveChunkSeconds { get; set; } = 2;

        /// <summary>How often the archive composer polls the segment list in milliseconds.</summary>
        public int ArchiveComposerPollMilliseconds { get; set; } = 250;

        /// <summary>Hard per-file archive split cap in minutes (same bucket metadata continues in a new file).</summary>
        public int ArchiveMaxRecordingMinutes { get; set; } = 360;

        /// <summary>How often the archive retention and orphan sweep runs in seconds.</summary>
        public int ArchiveRetentionSweepSeconds { get; set; } = 300;

        /// <summary>Grace before an unreferenced recording file is removed by the periodic orphan sweep.</summary>
        public int ArchiveOrphanGraceMinutes { get; set; } = 60;
    }
}
