using Fluxy.Core.Streams.Enums;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Owns the running generated stream processes, their PID/status persistence and their
    /// retry/failover/reconciliation lifecycle.
    /// </summary>
    public interface IStreamProcessSupervisor
    {
        /// <summary>Starts supervising one generated stream, or keeps a live one (idempotent).</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<VideoStreamOutcome> StartAsync(Guid streamId, CancellationToken cancellationToken = default);

        /// <summary>Stops one generated stream and tears down its process and public clients.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<VideoStreamOutcome> StopAsync(Guid streamId, CancellationToken cancellationToken = default);

        /// <summary>Replaces one generated stream's process, checking ffmpeg availability first.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<VideoStreamOutcome> RestartAsync(Guid streamId, CancellationToken cancellationToken = default);

        /// <summary>Whether a supervised live child currently exists for the stream.</summary>
        /// <param name="streamId">Stream identifier.</param>
        bool HasLiveProcess(Guid streamId);

        /// <summary>Whether the supervisor retains runtime state/loop for the stream.</summary>
        /// <param name="streamId">Stream identifier.</param>
        bool HasRuntime(Guid streamId);

        /// <summary>
        /// Stops and clears any supervised runtime/output/connections for a stream without
        /// requiring the catalogue row to still exist. Idempotent; never records a problem.
        /// Answers false when a running process could not be confirmed stopped; in that case
        /// the row PID/ActiveSource, supervisor tracking, output and live connections are left
        /// untouched so the caller can refuse the catalogue mutation and reconciliation can
        /// still manage the process.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> TeardownAsync(Guid streamId, CancellationToken cancellationToken = default);
    }
}
