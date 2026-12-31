using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// The P3b no-op archive recording seam: creates no files, rows, retention or timeshift data.
    /// </summary>
    public sealed class NullArchiveRecordingHook : IArchiveRecordingHook
    {
        /// <inheritdoc />
        public Task OnStreamStartedAsync(
            StreamArchiveContext context,
            CancellationToken cancellationToken = default)
        {
            _ = context;
            _ = cancellationToken;
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task OnStreamStoppedAsync(
            Guid streamId,
            string reason,
            CancellationToken cancellationToken = default)
        {
            _ = streamId;
            _ = reason;
            _ = cancellationToken;
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task OnStreamConfigurationChangedAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            _ = streamId;
            _ = cancellationToken;
            return Task.CompletedTask;
        }
    }
}
