using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Resolves, validates and opens one public stream request: visibility, stream-type and
    /// capability gates, redirect fast-path, connection slot and source selection.
    /// </summary>
    public interface IStreamRelayService
    {
        /// <summary>
        /// Opens one public stream request and returns the controller-facing outcome. Any
        /// connection opened is either returned inside a <see cref="RelaySession"/> or ended before
        /// a refusal is answered.
        /// </summary>
        /// <param name="request">Validated request facts after the guard.</param>
        /// <param name="cancellationToken">Token cancelled when the client aborts.</param>
        Task<RelayOutcome> OpenAsync(
            RelayRequest request,
            CancellationToken cancellationToken = default);
    }
}
