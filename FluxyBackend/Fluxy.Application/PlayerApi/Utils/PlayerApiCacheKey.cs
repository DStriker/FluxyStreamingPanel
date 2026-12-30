using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Fluxy.Application.PlayerApi.Utils
{
    /// <summary>
    /// Builds the Redis cache key of one Player API response: a fixed versioned prefix followed
    /// by the lower-case SHA-256 hex of a canonical length-prefixed input.
    /// </summary>
    /// <remarks>
    /// The input carries the version, the response family, the playlist id, the normalized path
    /// identifier (category/stream/vod/series id or empty) and the normalized page/limit. Length
    /// prefixes keep delimiters inside values from colliding. A valid UUID is normalized to its
    /// lower-case hyphenated form; a malformed identifier is kept as sent so distinct misses do
    /// not share an entry. There is no host and no content fingerprint: invalidation is TTL only.
    /// </remarks>
    public static class PlayerApiCacheKey
    {
        /// <summary>Prefix of every Player API cache key.</summary>
        public const string Prefix = "fluxy:player:v1:";

        /// <summary>Builds the full cache key for one response.</summary>
        /// <param name="family">Response family such as <c>base_info</c> or <c>vods</c>.</param>
        /// <param name="playlistId">Playlist id the request named.</param>
        /// <param name="pathId">Raw path identifier, or null when the family has none.</param>
        /// <param name="page">Normalized page, or null when the family is not paginated.</param>
        /// <param name="limit">Normalized limit, or null when the family is not paginated.</param>
        public static string Build(
            string family,
            string playlistId,
            string? pathId = null,
            int? page = null,
            int? limit = null)
        {
            var builder = new StringBuilder();

            Append(builder, "v1");
            Append(builder, family);
            Append(builder, playlistId);
            Append(builder, NormalizePathId(pathId));
            Append(builder, page is { } pageNumber
                ? pageNumber.ToString(CultureInfo.InvariantCulture)
                : string.Empty);
            Append(builder, limit is { } pageSize
                ? pageSize.ToString(CultureInfo.InvariantCulture)
                : string.Empty);

            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));

            return Prefix + Convert.ToHexString(digest).ToLowerInvariant();
        }

        /// <summary>
        /// Normalizes a path identifier: a parseable UUID becomes its lower-case hyphenated form,
        /// any other value is trimmed and kept; blank becomes empty.
        /// </summary>
        /// <param name="pathId">Raw path identifier, or null.</param>
        public static string NormalizePathId(string? pathId)
        {
            if (string.IsNullOrWhiteSpace(pathId))
            {
                return string.Empty;
            }

            var trimmed = pathId.Trim();

            return Guid.TryParse(trimmed, out var id)
                ? id.ToString("D")
                : trimmed;
        }

        private static void Append(StringBuilder builder, string value)
            => builder.Append(value.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(value)
                .Append('|');
    }
}
