namespace Fluxy.Core.Playlists.Models
{
    /// <summary>
    /// One validated public playlist download request handed from the controller to the service.
    /// </summary>
    /// <remarks>
    /// <see cref="PlaylistType"/> and <see cref="StreamType"/> are the raw route segments; the
    /// service applies the <c>m3u</c> and <c>ts</c> defaults and case-insensitive matching.
    /// <see cref="BaseUrl"/> is the already-resolved public authority (scheme and host with port)
    /// the absolute links are built from.
    /// </remarks>
    public sealed record PlaylistRequest
    {
        /// <summary>Playlist identifier from the route.</summary>
        public required string PlaylistId { get; init; }

        /// <summary>Raw playlist-type slug, or null for the default format.</summary>
        public string? PlaylistType { get; init; }

        /// <summary>Raw stream-type slug, or null for the default stream type.</summary>
        public string? StreamType { get; init; }

        /// <summary>Public base URL (<c>scheme://authority</c>) the links are prefixed with.</summary>
        public required string BaseUrl { get; init; }
    }
}
