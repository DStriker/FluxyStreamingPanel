using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Outcomes;

namespace Fluxy.Core.Playlists.Interfaces
{
    /// <summary>
    /// Builds and caches one public playlist download answer.
    /// </summary>
    /// <remarks>
    /// The service validates the requested format and stream type, resolves the subscription's
    /// effective capabilities, builds the ordered document, keys the fail-open cache with the
    /// document fingerprint and returns either the rendered body with its headers or a neutral
    /// refusal with the failure reason the controller records.
    /// </remarks>
    public interface IPlaylistService
    {
        /// <summary>Serves one public playlist request.</summary>
        /// <param name="request">Validated request facts including the resolved base URL.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PlaylistOutcome> GetPlaylistAsync(
            PlaylistRequest request,
            CancellationToken cancellationToken = default);
    }
}
