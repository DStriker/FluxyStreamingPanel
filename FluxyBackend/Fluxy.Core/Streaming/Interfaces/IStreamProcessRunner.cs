namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// The local-first runner that probes, starts, inspects and terminates managed ffmpeg
    /// processes.
    /// </summary>
    /// <remarks>
    /// Production resolves this contract to the local implementation; tests replace it with a
    /// fake. No production no-op implementation exists. The runner never invokes a shell and
    /// never downloads or installs anything.
    /// </remarks>
    public interface IStreamProcessRunner
    {
        /// <summary>Probes the configured executable and checks its exact version.</summary>
        /// <param name="cancellationToken">Token to cancel the probe.</param>
        Task<Outcomes.FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default);

        /// <summary>Starts one managed child process from the server-built spec.</summary>
        /// <param name="spec">Server-built argument list, working directory and output marker.</param>
        /// <param name="cancellationToken">Token to cancel starting the child.</param>
        Task<IStreamProcessHandle> StartAsync(
            Models.StreamProcessSpec spec,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Checks whether a persisted PID is the configured managed ffmpeg carrying the output
        /// marker. An unverified live process is never treated as killable.
        /// </summary>
        /// <param name="pid">Persisted process identifier.</param>
        /// <param name="outputMarker">Unique output directory the child writes.</param>
        /// <param name="cancellationToken">Token to cancel the inspection.</param>
        Task<Models.ManagedProcessInspection> InspectAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default);

        /// <summary>Terminates a verified managed process tree; never kills an unverified PID.</summary>
        /// <param name="pid">Persisted process identifier.</param>
        /// <param name="outputMarker">Unique output directory the child writes.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task TerminateAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default);
    }
}
