using Fluxy.Core.Epg.Outcomes;

namespace Fluxy.Core.Epg.Interfaces
{
    /// <summary>
    /// Serves the public programme guide for one playlist.
    /// </summary>
    /// <remarks>
    /// The playlist identifier is access validation only: the guide content and its cache are
    /// shared by the whole installation.
    /// </remarks>
    public interface IEpgGuideService
    {
        /// <summary>
        /// Validates the playlist identifier and its subscription state and answers the XMLTV
        /// guide, cached where possible.
        /// </summary>
        /// <param name="playlistId">Playlist identifier from the route.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The served document, or the neutral not-found outcome.</returns>
        Task<EpgGuideOutcome> GetGuideAsync(
            string playlistId,
            CancellationToken cancellationToken = default);
    }
}
