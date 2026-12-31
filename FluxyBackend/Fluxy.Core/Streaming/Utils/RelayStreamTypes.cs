using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// Parses and names the live/audio stream-type segment and decides whether an effective
    /// subscription output format allows it.
    /// </summary>
    public static class RelayStreamTypes
    {
        /// <summary>
        /// Parses a optional stream-type segment: absent or blank is <c>ts</c>; <c>ts</c>/<c>hls</c>
        /// compare case-insensitively; anything else answers false.
        /// </summary>
        /// <param name="value">Raw route segment, or null.</param>
        /// <param name="streamType">The parsed type when the value names one.</param>
        public static bool TryParse(string? value, out RelayStreamType streamType)
        {
            var text = value?.Trim().ToLowerInvariant();

            switch (text)
            {
                case null:
                case "":
                case "ts":
                    streamType = RelayStreamType.MpegTs;
                    return true;

                case "hls":
                    streamType = RelayStreamType.Hls;
                    return true;

                default:
                    streamType = default;
                    return false;
            }
        }

        /// <summary>The path spelling of a stream type: <c>ts</c> or <c>hls</c>.</summary>
        public static string NameOf(RelayStreamType streamType) => streamType switch
        {
            RelayStreamType.MpegTs => "ts",
            RelayStreamType.Hls => "hls",
            _ => throw new ArgumentOutOfRangeException(
                nameof(streamType),
                streamType,
                "No name is defined for that stream type.")
        };

        /// <summary>Whether an effective output-format flag set allows the requested type.</summary>
        public static bool Allows(
            SubscriptionOutputFormat formats,
            RelayStreamType streamType) => streamType is RelayStreamType.MpegTs
            ? formats.HasFlag(SubscriptionOutputFormat.MpegTs)
            : formats.HasFlag(SubscriptionOutputFormat.Hls);

        /// <summary>
        /// D22 effective type of a Redirect target: <c>hls</c> when the first source path ends
        /// <c>.m3u8</c>, else <c>ts</c>.
        /// </summary>
        public static RelayStreamType RedirectEffectiveType(IReadOnlyList<string> sources)
        {
            if (sources.Count == 0)
            {
                return RelayStreamType.MpegTs;
            }

            var first = sources[0];

            if (Uri.TryCreate(first, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                return RelayStreamType.Hls;
            }

            return RelayStreamType.MpegTs;
        }
    }
}
