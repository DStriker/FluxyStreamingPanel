namespace Fluxy.Core.Playlists.Enums
{
    /// <summary>
    /// The stream type a playlist is requested for and the effective type a stream link carries.
    /// </summary>
    /// <remarks>
    /// The wire names are the two lower-case slugs accepted by
    /// <c>GET /playlist/{playlist-id}/{playlist-type?}/{stream-type?}</c>: <c>ts</c> and
    /// <c>hls</c>. This is not an ordered scale - the two members are delivery shapes, not levels
    /// of anything.
    /// </remarks>
    public enum PlaylistStreamType
    {
        /// <summary>MPEG-TS, the default when the request names no stream type.</summary>
        Ts = 0,

        /// <summary>HLS, the segmented browser-friendly delivery shape.</summary>
        Hls = 1
    }
}
