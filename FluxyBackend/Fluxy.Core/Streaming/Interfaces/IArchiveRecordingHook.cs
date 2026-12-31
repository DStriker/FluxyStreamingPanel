using Fluxy.Core.Streaming.Models;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// The archive recording seam around generated streams. Since P3c the production hook is
    /// <c>ArchiveRecordingHook</c>; the no-op remains a test-only implementation.
    /// </summary>
    public interface IArchiveRecordingHook
    {
        /// <summary>Called when a Permanent stream process starts or reaches ready output.</summary>
        /// <param name="context">Stream, process, source and output facts.</param>
        /// <param name="cancellationToken">Token to cancel the hook.</param>
        Task OnStreamStartedAsync(
            StreamArchiveContext context,
            CancellationToken cancellationToken = default);

        /// <summary>Called when a Permanent stream stops or its process exits.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="reason">Fixed generic stop/exit reason.</param>
        /// <param name="cancellationToken">Token to cancel the hook.</param>
        Task OnStreamStoppedAsync(
            Guid streamId,
            string reason,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Called after a successful stream update that changed the Permanent type or archive
        /// length; the hook reloads the row and starts/stops the recorder accordingly.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the hook.</param>
        Task OnStreamConfigurationChangedAsync(
            Guid streamId,
            CancellationToken cancellationToken = default);
    }
}
