using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Utils;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Builds the Redis cache key of one rendered playlist: a fixed versioned prefix followed by
    /// the lower-case SHA-256 hex of a canonical length-prefixed input.
    /// </summary>
    /// <remarks>
    /// The input carries the version, the request base URL (scheme and authority, including the
    /// port), the playlist id, the canonical slug, the effective requested stream type and the
    /// document fingerprint. Length prefixes keep delimiters inside values from colliding. Two
    /// hosts or schemes therefore never share an entry and any output-affecting content or
    /// configuration change produces a new key immediately.
    /// </remarks>
    public static class PlaylistCacheKey
    {
        /// <summary>Prefix of every playlist cache key.</summary>
        public const string Prefix = "fluxy:playlist:v1:";

        /// <summary>Builds the full cache key for one rendered playlist.</summary>
        /// <param name="baseUrl">Resolved public base URL (<c>scheme://authority</c>).</param>
        /// <param name="playlistId">Stored playlist identifier.</param>
        /// <param name="slug">Canonical lower-case format slug.</param>
        /// <param name="streamType">Effective requested stream type.</param>
        /// <param name="fingerprint">Document fingerprint.</param>
        public static string Build(
            string baseUrl,
            string playlistId,
            string slug,
            PlaylistStreamType streamType,
            string fingerprint)
        {
            var builder = new StringBuilder();

            Append(builder, "v1");
            Append(builder, baseUrl);
            Append(builder, playlistId);
            Append(builder, slug);
            Append(builder, PlaylistStreamTypes.WireName(streamType));
            Append(builder, fingerprint);

            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));

            return Prefix + Convert.ToHexString(digest).ToLowerInvariant();
        }

        private static void Append(StringBuilder builder, string value)
            => builder.Append(value.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(value)
                .Append('|');
    }
}
