namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// What an inspection of a persisted process identifier concluded.
    /// </summary>
    public enum ManagedProcessState
    {
        /// <summary>No process with that identifier is running.</summary>
        Missing = 0,

        /// <summary>The process is the configured managed ffmpeg with the expected output marker.</summary>
        Verified = 1,

        /// <summary>A process exists but could not be verified as the managed child; never killed.</summary>
        NotVerified = 2
    }
}
