using Fluxy.Core.Content.Enums;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;

namespace Fluxy.Core.Playlists.Utils
{
    /// <summary>
    /// The consolidated playlist format catalog: fourteen stable wire slugs derived from the
    /// sixteen product-spec bullets by merging identical device-template structures.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Product-spec bullet mapping (all sixteen bullets are covered; none is dropped):</b>
    /// <list type="bullet">
    /// <item><description>M3U -> <c>m3u</c></description></item>
    /// <item><description>M3U Short -> <c>m3u_short</c></description></item>
    /// <item><description>Enigma2 OE 1.6 -> <c>enigma2_oe16</c></description></item>
    /// <item><description>Dreambox OE 2.0 -> <c>dreambox_oe20</c></description></item>
    /// <item><description>GigaBlue -> <c>gigablue</c></description></item>
    /// <item><description>Octagon -> <c>octagon</c></description></item>
    /// <item><description>StarLive v3 -> <c>starlive_v3</c></description></item>
    /// <item><description>StarLive v4 -> <c>starlive_v4</c></description></item>
    /// <item><description>StarLive v5 -> <c>starlive_v5</c></description></item>
    /// <item><description>WebTV List -> <c>webtv_list</c></description></item>
    /// <item><description>Ariva -> <c>starlive_v3</c> (identical <c>name,url</c> body)</description></item>
    /// <item><description>Spark -> <c>spark</c></description></item>
    /// <item><description>Geant / Starsat / Tiger -> <c>gst</c></description></item>
    /// <item><description>Fortec999 / Starport -> <c>ipset_cfg</c></description></item>
    /// <item><description>Sunplus -> <c>ipset_cfg</c> (identical <c>IPTV: { {name} } { {url} }</c> body)</description></item>
    /// <item><description>Zorro -> <c>zorro</c></description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Formats were documented from the Xtream_main reference at commit
    /// <c>e39f9e085e73318d5e3208063889e63ac332efa1</c> (<c>database.sql</c> <c>devices</c>
    /// templates and <c>functions.php</c> <c>GenerateList</c>, GPL-3.0); no code or asset is
    /// copied. All formats emit all four content kinds.
    /// </para>
    /// <para>
    /// Catalog order is the documented order below. Matching is case-insensitive and returns the
    /// canonical descriptor, so the canonical lower-case slug is what a filename carries.
    /// </para>
    /// </remarks>
    public static class PlaylistFormatCatalog
    {
        /// <summary>Slug the bare <c>/playlist/{playlist-id}</c> route resolves to.</summary>
        public const string DefaultSlug = "m3u";

        private static readonly IReadOnlyList<ContentType> AllKinds =
        [
            ContentType.VideoStream,
            ContentType.AudioStream,
            ContentType.VideoOnDemand,
            ContentType.Series
        ];

        private const string M3uMediaType = "audio/x-mpegurl; charset=utf-8";
        private const string TextMediaType = "text/plain; charset=utf-8";
        private const string JsonMediaType = "application/json; charset=utf-8";
        private const string XmlMediaType = "application/xml; charset=utf-8";

        /// <summary>Every catalog descriptor, in catalog order.</summary>
        public static IReadOnlyList<PlaylistFormatDescriptor> All { get; } =
        [
            Format("m3u", "M3U", PlaylistFormatFamily.M3u, ".m3u", M3uMediaType),
            Format("m3u_short", "M3U Short", PlaylistFormatFamily.M3u, ".m3u", M3uMediaType),
            Format("enigma2_oe16", "Enigma2 OE 1.6", PlaylistFormatFamily.Enigma2, ".tv", TextMediaType),
            Format("dreambox_oe20", "Dreambox OE 2.0", PlaylistFormatFamily.Enigma2, ".tv", TextMediaType),
            Format("gigablue", "GigaBlue", PlaylistFormatFamily.Enigma2, ".tv", TextMediaType),
            Format("octagon", "Octagon", PlaylistFormatFamily.Enigma2, ".feed", TextMediaType),
            Format("starlive_v3", "StarLive v3 / Ariva", PlaylistFormatFamily.M3u, ".txt", TextMediaType),
            Format("starlive_v4", "StarLive v4", PlaylistFormatFamily.M3u, ".txt", TextMediaType),
            Format("starlive_v5", "StarLive v5", PlaylistFormatFamily.M3u, ".json", JsonMediaType),
            Format("webtv_list", "WebTV List", PlaylistFormatFamily.M3u, ".txt", TextMediaType),
            Format("spark", "Spark", PlaylistFormatFamily.M3u, ".xml", XmlMediaType),
            Format("gst", "Geant / Starsat / Tiger", PlaylistFormatFamily.M3u, ".txt", TextMediaType),
            Format("ipset_cfg", "Fortec999 / Starport / Sunplus", PlaylistFormatFamily.M3u, ".cfg", TextMediaType),
            Format("zorro", "Zorro", PlaylistFormatFamily.M3u, ".cfg", TextMediaType)
        ];

        /// <summary>
        /// Resolves a raw slug to its canonical descriptor, case-insensitively.
        /// </summary>
        /// <param name="slug">Raw slug from the route or a document.</param>
        /// <param name="descriptor">Canonical descriptor when matched.</param>
        public static bool TryGet(string? slug, out PlaylistFormatDescriptor descriptor)
        {
            var trimmed = slug?.Trim();

            if (!string.IsNullOrEmpty(trimmed))
            {
                foreach (var candidate in All)
                {
                    if (candidate.Slug.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        descriptor = candidate;
                        return true;
                    }
                }
            }

            descriptor = null!;
            return false;
        }

        private static PlaylistFormatDescriptor Format(
            string slug,
            string displayName,
            PlaylistFormatFamily family,
            string extension,
            string mediaType) => new()
            {
                Slug = slug,
                DisplayName = displayName,
                Family = family,
                ContentKinds = AllKinds,
                Extension = extension,
                MediaType = mediaType
            };
    }
}
