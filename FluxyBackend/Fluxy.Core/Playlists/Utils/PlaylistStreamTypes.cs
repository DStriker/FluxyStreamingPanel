using Fluxy.Core.Playlists.Enums;

namespace Fluxy.Core.Playlists.Utils
{
    /// <summary>
    /// Wire names and parsing of the two playlist stream types.
    /// </summary>
    /// <remarks>
    /// The route segments are matched case-insensitively after trimming; anything other than
    /// <c>ts</c> or <c>hls</c> is an unknown stream type the service refuses as
    /// <c>unknown_id</c>. The default when the route names none is <c>ts</c>.
    /// </remarks>
    public static class PlaylistStreamTypes
    {
        /// <summary>Stream type the bare route defaults to.</summary>
        public const PlaylistStreamType Default = PlaylistStreamType.Ts;

        /// <summary>Parses a raw stream-type slug, case-insensitively.</summary>
        /// <param name="value">Raw slug, or null.</param>
        /// <param name="streamType">Parsed stream type when matched.</param>
        public static bool TryParse(string? value, out PlaylistStreamType streamType)
        {
            var trimmed = value?.Trim();

            if (string.Equals(trimmed, "ts", StringComparison.OrdinalIgnoreCase))
            {
                streamType = PlaylistStreamType.Ts;
                return true;
            }

            if (string.Equals(trimmed, "hls", StringComparison.OrdinalIgnoreCase))
            {
                streamType = PlaylistStreamType.Hls;
                return true;
            }

            streamType = default;
            return false;
        }

        /// <summary>Canonical lower-case wire name of a stream type.</summary>
        /// <param name="streamType">Stream type to name.</param>
        public static string WireName(PlaylistStreamType streamType) => streamType switch
        {
            PlaylistStreamType.Ts => "ts",
            PlaylistStreamType.Hls => "hls",
            _ => throw new ArgumentOutOfRangeException(
                nameof(streamType),
                streamType,
                "Unknown playlist stream type.")
        };
    }
}
