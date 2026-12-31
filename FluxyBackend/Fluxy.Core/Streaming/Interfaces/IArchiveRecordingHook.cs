using Fluxy.Core.Streaming.Models;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// The P3c archive recording seam. P3b implements only a no-op that creates no files or rows.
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
    }
}
