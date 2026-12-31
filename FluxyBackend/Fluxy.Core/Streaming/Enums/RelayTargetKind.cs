namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// Which content family one public stream request names, deciding which table the target is
    /// resolved against.
    /// </summary>
    public enum RelayTargetKind
    {
        /// <summary>A configured live video stream.</summary>
        Video = 1,

        /// <summary>A configured live audio stream.</summary>
        Audio = 2,

        /// <summary>An on-demand video item.</summary>
        Vod = 3,

        /// <summary>A series episode.</summary>
        Episode = 4
    }
}
