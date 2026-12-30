namespace Fluxy.Core.Playlists.Enums
{
    /// <summary>
    /// The kind of content one playlist entry was rendered from.
    /// </summary>
    /// <remarks>
    /// The four content kinds are the ones a bouquet can carry: video streams, audio streams,
    /// on-demand videos and the episodes a series expands to. The renderer uses the kind for the
    /// handful of format differences that depend on it (the Enigma2 Dreambox ESR value, for
    /// example), never as a filter.
    /// </remarks>
    public enum PlaylistEntryKind
    {
        /// <summary>A live or on-demand video stream, linked under <c>/live</c>.</summary>
        VideoStream = 0,

        /// <summary>An audio stream, linked under <c>/audio</c>.</summary>
        AudioStream = 1,

        /// <summary>An on-demand video item, linked under <c>/vod</c>.</summary>
        Vod = 2,

        /// <summary>An active episode of a visible series, linked under <c>/series</c>.</summary>
        Episode = 3
    }
}
