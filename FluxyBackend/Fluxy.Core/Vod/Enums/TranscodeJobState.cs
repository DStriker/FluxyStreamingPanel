namespace Fluxy.Core.Vod.Enums
{
    /// <summary>
    /// Lifecycle state of one in-memory transcode job snapshot.
    /// </summary>
    public enum TranscodeJobState
    {
        /// <summary>The job is encoding right now.</summary>
        Running = 1,

        /// <summary>The job finished and switched the catalogue row.</summary>
        Succeeded = 2,

        /// <summary>The job ended without changing the row.</summary>
        Failed = 3
    }
}
