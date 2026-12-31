using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Serves ffmpeg-generated Permanent/playlist-family output through the public <c>/live</c>
    /// route.
    /// </summary>
    public interface IGeneratedStreamService
    {
        /// <summary>
        /// Opens a generated TS stream, an HLS entry (session redirect), or a sessionized HLS
        /// playlist fetch for a visible target.
        /// </summary>
        /// <param name="request">Guard-resolved request facts.</param>
        /// <param name="target">Visible generated target.</param>
        /// <param name="maxConnections">Effective connection ceiling, or null.</param>
        /// <param name="streamType">Already validated requested stream type.</param>
        /// <param name="cancellationToken">Token cancelled when the client aborts.</param>
        Task<RelayOutcome> OpenAsync(
            RelayRequest request,
            RelayTarget target,
            int? maxConnections,
            RelayStreamType streamType,
            CancellationToken cancellationToken = default);

        /// <summary>Serves one sessionized HLS segment artifact, or null for a neutral refusal.</summary>
        /// <param name="request">Guard-resolved request facts including session.</param>
        /// <param name="segment">Raw segment route segment.</param>
        /// <param name="cancellationToken">Token cancelled when the client aborts.</param>
        Task<RelaySession?> OpenSegmentAsync(
            RelayRequest request,
            string segment,
            CancellationToken cancellationToken = default);
    }
}
