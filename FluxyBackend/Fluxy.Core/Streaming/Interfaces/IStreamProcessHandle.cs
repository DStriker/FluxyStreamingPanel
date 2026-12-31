namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// One running managed child process started by <see cref="IStreamProcessRunner"/>.
    /// </summary>
    public interface IStreamProcessHandle
    {
        /// <summary>Process identifier of the child.</summary>
        int Pid { get; }

        /// <summary>Completes with the child's exit code when it exits.</summary>
        Task<int> ExitTask { get; }

        /// <summary>Whether the child has already exited.</summary>
        bool HasExited { get; }

        /// <summary>
        /// Waits the grace period, then kills the entire process tree so the child is never
        /// left running.
        /// </summary>
        /// <param name="grace">How long to wait for a clean exit before killing.</param>
        /// <param name="cancellationToken">Token to cancel the wait before killing.</param>
        Task TerminateAsync(TimeSpan grace, CancellationToken cancellationToken = default);
    }
}
