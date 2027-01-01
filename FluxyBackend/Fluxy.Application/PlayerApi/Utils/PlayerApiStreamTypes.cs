using Fluxy.Core.Streams.Enums;

namespace Fluxy.Application.PlayerApi.Utils
{
    /// <summary>
    /// Maps a stream kind to the frozen public wire name and decides whether the kind is one
    /// of the generated family the HLS-first player can play.
    /// </summary>
    /// <remarks>
    /// The wire names are public API vocabulary and are intentionally not the enum member
    /// names: <c>ondemand</c> and <c>onlineseries</c> carry no separator, and they must stay
    /// stable if a member is renamed in code. HLS capability is a fact about the kind alone;
    /// the subscription's effective output formats are applied by the service beside this
    /// classification.
    /// </remarks>
    public static class PlayerApiStreamTypes
    {
        /// <summary>Returns the frozen lower-case wire name of a stream kind.</summary>
        /// <param name="type">Stream kind to name.</param>
        public static string WireName(VideoStreamType type) => type switch
        {
            VideoStreamType.Permanent => "permanent",
            VideoStreamType.OnDemand => "ondemand",
            VideoStreamType.Redirect => "redirect",
            VideoStreamType.OnlineSeries => "onlineseries",
            VideoStreamType.VodPlaylist => "vodplaylist",
            VideoStreamType.FilePlaylist => "fileplaylist",
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "Unknown stream type.")
        };

        /// <summary>
        /// Whether the kind belongs to the generated family that can deliver HLS
        /// (<c>Permanent</c>, <c>OnlineSeries</c>, <c>VodPlaylist</c>, <c>FilePlaylist</c>).
        /// </summary>
        /// <param name="type">Stream kind to classify.</param>
        public static bool IsHlsCapableType(VideoStreamType type)
            => type is VideoStreamType.Permanent
                or VideoStreamType.OnlineSeries
                or VideoStreamType.VodPlaylist
                or VideoStreamType.FilePlaylist;
    }
}
