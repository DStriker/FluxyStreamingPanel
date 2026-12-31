using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The verdict of inspecting one persisted process identifier.
    /// </summary>
    public sealed record ManagedProcessInspection
    {
        /// <summary>Process identifier that was inspected.</summary>
        public required int Pid { get; init; }

        /// <summary>Whether the process is absent, verified managed or unverified.</summary>
        public required ManagedProcessState State { get; init; }

        /// <summary>No process with that identifier exists.</summary>
        public static ManagedProcessInspection Missing(int pid) => new()
        {
            Pid = pid,
            State = ManagedProcessState.Missing
        };

        /// <summary>The process is the configured managed ffmpeg carrying the output marker.</summary>
        public static ManagedProcessInspection Verified(int pid) => new()
        {
            Pid = pid,
            State = ManagedProcessState.Verified
        };

        /// <summary>A process exists but could not be verified as the managed child.</summary>
        public static ManagedProcessInspection NotVerified(int pid) => new()
        {
            Pid = pid,
            State = ManagedProcessState.NotVerified
        };
    }
}
