using System.Security.Cryptography;
using System.Text;

namespace Fluxy.Core.Epg.Utils
{
    /// <summary>
    /// Computes the fixed-length, collision-resistant XMLTV channel id for one exact
    /// <c>(epg_source_id, epg_channel_key)</c> pair.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The algorithm and domain prefix are a frozen public contract: source UUID in lower-case
    /// hyphenless form, the literal
    /// <c>fluxy.epg.channel.v1:</c>, the source id and the raw stored channel key joined with
    /// colons as UTF-8 bytes, SHA-256, first 16 bytes as lower-case hex, prefixed with
    /// <c>epg-</c>. The result is always 36 ASCII characters (<c>epg-</c> plus 32 lower-case hex
    /// digits). The key is used exactly as stored, ordinal and case-sensitive, with no Unicode
    /// normalization, trimming or XML sanitization; the fixed-width source and version prefix
    /// keep the colon delimiter unambiguous even when the key contains colons.
    /// </para>
    /// <para>
    /// Any source rename or URL change keeps the same id because neither participates; changing
    /// the key or recreating the source (a different UUID) produces a different id. Different
    /// sources using the same key therefore always produce different ids, and two streams naming
    /// the same source and key produce the same id. The raw key stays the admin/display value and
    /// is never the XMLTV channel id.
    /// </para>
    /// </remarks>
    public static class EpgChannelId
    {
        private const string AlgorithmPrefix = "fluxy.epg.channel.v1:";
        private const string IdPrefix = "epg-";

        /// <summary>
        /// Computes the XMLTV channel id for one exact source and raw channel-key pair.
        /// </summary>
        /// <param name="sourceId">Guide source identifier.</param>
        /// <param name="channelKey">
        /// Raw stored channel key, exact ordinal and case-sensitive; empty is stable in this
        /// helper, while operator configuration refuses blank keys.
        /// </param>
        /// <returns>A 36-character lower-case ASCII id matching <c>^epg-[0-9a-f]{32}$</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="channelKey"/> is null.</exception>
        public static string For(Guid sourceId, string channelKey)
        {
            if (channelKey is null)
            {
                throw new ArgumentNullException(nameof(channelKey));
            }

            var source = sourceId.ToString("N").ToLowerInvariant();
            var material = Encoding.UTF8.GetBytes(AlgorithmPrefix + source + ":" + channelKey);
            var digest = SHA256.HashData(material);

            return IdPrefix + Convert.ToHexString(digest, 0, 16).ToLowerInvariant();
        }
    }
}
