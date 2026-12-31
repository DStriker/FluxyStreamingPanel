namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// The transport format a live or audio request names, or the effective type of a redirect.
    /// </summary>
    public enum RelayStreamType
    {
        /// <summary>MPEG-TS, the default stream type.</summary>
        MpegTs = 1,

        /// <summary>HLS, requested or derived from an <c>.m3u8</c> source.</summary>
        Hls = 2
    }
}
