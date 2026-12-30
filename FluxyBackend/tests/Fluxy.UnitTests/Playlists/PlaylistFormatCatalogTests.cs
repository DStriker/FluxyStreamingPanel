using Fluxy.Core.Content.Enums;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Utils;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// Pins the consolidated fourteen-slug playlist catalog, its order, families, extensions and
    /// media types, case-insensitive canonical lookup and the two stream-type wire names.
    /// </summary>
    public sealed class PlaylistFormatCatalogTests
    {
        [Fact]
        public void CatalogHasExactlyTheFourteenCanonicalSlugsInOrder()
        {
            Assert.Equal(
                [
                    "m3u",
                    "m3u_short",
                    "enigma2_oe16",
                    "dreambox_oe20",
                    "gigablue",
                    "octagon",
                    "starlive_v3",
                    "starlive_v4",
                    "starlive_v5",
                    "webtv_list",
                    "spark",
                    "gst",
                    "ipset_cfg",
                    "zorro"
                ],
                PlaylistFormatCatalog.All.Select(entry => entry.Slug).ToArray());
            Assert.Equal(14, PlaylistFormatCatalog.All.Count);
            Assert.Equal(
                14,
                PlaylistFormatCatalog.All.Select(entry => entry.Slug).Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void FamiliesExtensionsMediaTypesAndContentKindsMatchTheDesignTable()
        {
            var expected = new Dictionary<string, (PlaylistFormatFamily Family, string Extension, string MediaType)>
            {
                ["m3u"] = (PlaylistFormatFamily.M3u, ".m3u", "audio/x-mpegurl; charset=utf-8"),
                ["m3u_short"] = (PlaylistFormatFamily.M3u, ".m3u", "audio/x-mpegurl; charset=utf-8"),
                ["enigma2_oe16"] = (PlaylistFormatFamily.Enigma2, ".tv", "text/plain; charset=utf-8"),
                ["dreambox_oe20"] = (PlaylistFormatFamily.Enigma2, ".tv", "text/plain; charset=utf-8"),
                ["gigablue"] = (PlaylistFormatFamily.Enigma2, ".tv", "text/plain; charset=utf-8"),
                ["octagon"] = (PlaylistFormatFamily.Enigma2, ".feed", "text/plain; charset=utf-8"),
                ["starlive_v3"] = (PlaylistFormatFamily.M3u, ".txt", "text/plain; charset=utf-8"),
                ["starlive_v4"] = (PlaylistFormatFamily.M3u, ".txt", "text/plain; charset=utf-8"),
                ["starlive_v5"] = (PlaylistFormatFamily.M3u, ".json", "application/json; charset=utf-8"),
                ["webtv_list"] = (PlaylistFormatFamily.M3u, ".txt", "text/plain; charset=utf-8"),
                ["spark"] = (PlaylistFormatFamily.M3u, ".xml", "application/xml; charset=utf-8"),
                ["gst"] = (PlaylistFormatFamily.M3u, ".txt", "text/plain; charset=utf-8"),
                ["ipset_cfg"] = (PlaylistFormatFamily.M3u, ".cfg", "text/plain; charset=utf-8"),
                ["zorro"] = (PlaylistFormatFamily.M3u, ".cfg", "text/plain; charset=utf-8")
            };

            foreach (var descriptor in PlaylistFormatCatalog.All)
            {
                var row = expected[descriptor.Slug];
                Assert.Equal(row.Family, descriptor.Family);
                Assert.Equal(row.Extension, descriptor.Extension);
                Assert.Equal(row.MediaType, descriptor.MediaType);
                Assert.Equal(
                    [
                        ContentType.VideoStream,
                        ContentType.AudioStream,
                        ContentType.VideoOnDemand,
                        ContentType.Series
                    ],
                    descriptor.ContentKinds.ToArray());
                Assert.False(string.IsNullOrWhiteSpace(descriptor.DisplayName));
            }
        }

        [Theory]
        [InlineData("m3u", "m3u")]
        [InlineData("M3U", "m3u")]
        [InlineData("  M3U_Short ", "m3u_short")]
        [InlineData("Enigma2_OE16", "enigma2_oe16")]
        [InlineData("DREAMBOX_OE20", "dreambox_oe20")]
        [InlineData("STARLIVE_V3", "starlive_v3")]
        [InlineData("Zorro", "zorro")]
        public void LookupIsCaseInsensitiveAndReturnsCanonicalSlug(string raw, string canonical)
        {
            Assert.True(PlaylistFormatCatalog.TryGet(raw, out var descriptor));
            Assert.Equal(canonical, descriptor.Slug);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("unknown")]
        [InlineData("ariva")]
        [InlineData("sunplus")]
        public void UnknownSlugsAreRefused(string? raw)
        {
            Assert.False(PlaylistFormatCatalog.TryGet(raw, out _));
        }

        [Theory]
        [InlineData("ts", PlaylistStreamType.Ts, "ts")]
        [InlineData("TS", PlaylistStreamType.Ts, "ts")]
        [InlineData(" hls ", PlaylistStreamType.Hls, "hls")]
        [InlineData("HLS", PlaylistStreamType.Hls, "hls")]
        public void StreamTypesParseCaseInsensitivelyAndWireNamesAreLowercase(
            string raw,
            PlaylistStreamType expected,
            string wire)
        {
            Assert.True(PlaylistStreamTypes.TryParse(raw, out var parsed));
            Assert.Equal(expected, parsed);
            Assert.Equal(wire, PlaylistStreamTypes.WireName(parsed));
            Assert.Equal(PlaylistStreamType.Ts, PlaylistStreamTypes.Default);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("dash")]
        [InlineData("mpegts")]
        public void UnknownStreamTypesAreRefused(string? raw)
        {
            Assert.False(PlaylistStreamTypes.TryParse(raw, out _));
        }

        [Fact]
        public void CacheTtlIsFiveMinutes()
        {
            Assert.Equal(300, PlaylistCacheTtl.Seconds);
            Assert.Equal(TimeSpan.FromMinutes(5), PlaylistCacheTtl.Duration);
        }
    }
}
