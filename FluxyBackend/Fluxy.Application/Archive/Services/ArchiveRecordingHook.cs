using Fluxy.Application.Archive.Services;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// The production archive recording hook: delegates every P3b stream lifecycle fact to the
    /// per-stream recorder supervisor. It never fails the caller because of an archive problem.
    /// </summary>
    public sealed class ArchiveRecordingHook : IArchiveRecordingHook
    {
        private readonly ArchiveRecorderSupervisor _supervisor;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRecordingHook"/> class.
        /// </summary>
        public ArchiveRecordingHook(ArchiveRecorderSupervisor supervisor)
        {
            _supervisor = supervisor;
        }

        /// <inheritdoc />
        public Task OnStreamStartedAsync(
            StreamArchiveContext context,
            CancellationToken cancellationToken = default)
            => _supervisor.HandleStreamStartedAsync(context, cancellationToken);

        /// <inheritdoc />
        public Task OnStreamStoppedAsync(
            Guid streamId,
            string reason,
            CancellationToken cancellationToken = default)
            => _supervisor.HandleStreamStoppedAsync(streamId, reason, cancellationToken);

        /// <inheritdoc />
        public Task OnStreamConfigurationChangedAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
            => _supervisor.HandleConfigurationChangedAsync(streamId, cancellationToken);
    }
}
