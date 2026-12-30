using Fluxy.Application.Playlists.Utils;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// Golden characterization of every one of the fourteen catalog formats for both requested
    /// stream types: exact header/record/footer structure, CRLF line endings, metadata fields,
    /// Enigma2 SID/ESR/URL encoding, Spark XML escaping, StarLive v5 JSON shape, WebTV footer,
    /// M3U quote escaping and the valid empty body of each format.
    /// </summary>
    public sealed class PlaylistRendererTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string BaseUrl = "https://media.example:8443";
        private const string BouquetName = "Fluxy IPTV";
        private const string StoredSid = ":0:19:1234:0:0:0:0:0:0:";
        private const string DefaultSid = ":0:1:0:0:0:0:0:0:0:";
        private const string Crlf = "\r\n";

        private static readonly Guid VideoId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid AudioId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        private static readonly Guid VodId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        private static readonly Guid EpisodeId = Guid.Parse("44444444-4444-4444-4444-444444444444");

        [Theory]
        [InlineData("m3u", PlaylistStreamType.Ts)]
        [InlineData("m3u", PlaylistStreamType.Hls)]
        [InlineData("m3u_short", PlaylistStreamType.Ts)]
        [InlineData("m3u_short", PlaylistStreamType.Hls)]
        [InlineData("enigma2_oe16", PlaylistStreamType.Ts)]
        [InlineData("enigma2_oe16", PlaylistStreamType.Hls)]
        [InlineData("dreambox_oe20", PlaylistStreamType.Ts)]
        [InlineData("dreambox_oe20", PlaylistStreamType.Hls)]
        [InlineData("gigablue", PlaylistStreamType.Ts)]
        [InlineData("gigablue", PlaylistStreamType.Hls)]
        [InlineData("octagon", PlaylistStreamType.Ts)]
        [InlineData("octagon", PlaylistStreamType.Hls)]
        [InlineData("starlive_v3", PlaylistStreamType.Ts)]
        [InlineData("starlive_v3", PlaylistStreamType.Hls)]
        [InlineData("starlive_v4", PlaylistStreamType.Ts)]
        [InlineData("starlive_v4", PlaylistStreamType.Hls)]
        [InlineData("starlive_v5", PlaylistStreamType.Ts)]
        [InlineData("starlive_v5", PlaylistStreamType.Hls)]
        [InlineData("webtv_list", PlaylistStreamType.Ts)]
        [InlineData("webtv_list", PlaylistStreamType.Hls)]
        [InlineData("spark", PlaylistStreamType.Ts)]
        [InlineData("spark", PlaylistStreamType.Hls)]
        [InlineData("gst", PlaylistStreamType.Ts)]
        [InlineData("gst", PlaylistStreamType.Hls)]
        [InlineData("ipset_cfg", PlaylistStreamType.Ts)]
        [InlineData("ipset_cfg", PlaylistStreamType.Hls)]
        [InlineData("zorro", PlaylistStreamType.Ts)]
        [InlineData("zorro", PlaylistStreamType.Hls)]
        public void EveryCatalogFormatMatchesItsGoldenBodyForBothStreamTypes(
            string slug,
            PlaylistStreamType streamType)
        {
            var wire = streamType is PlaylistStreamType.Ts ? "ts" : "hls";
            var expected = ExpectedGolden(slug, wire);

            var actual = PlaylistRenderer.Render(Document(slug, streamType), BaseUrl);

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void M3uReplacesQuotesInAttributeValuesButNotInTheDisplayName()
        {
            var entry = Entry(
                PlaylistEntryKind.VideoStream,
                VideoId,
                "He said \"Hi\"",
                "News \"X\"",
                "https://logo.test/a\"b.png",
                "/live/" + PlaylistId + "/" + VideoId.ToString("D") + "/ts");
            entry = entry with
            {
                EpgChannelId = null,
                Enigma2Sid = null,
                StreamType = PlaylistStreamType.Ts
            };

            var body = PlaylistRenderer.Render(Document("m3u", PlaylistStreamType.Ts, [entry]), BaseUrl);

            Assert.Contains(
                "#EXTINF:-1 tvg-id=\"\" tvg-name=\"He said 'Hi'\" tvg-logo=\"https://logo.test/a'b.png\" " +
                "group-title=\"News 'X'\",He said \"Hi\"" + Crlf,
                body,
                StringComparison.Ordinal);
        }

        [Fact]
        public void SparkEscapesXmlAttributeValuesAndInvalidCharacters()
        {
            var entry = Entry(
                PlaylistEntryKind.Vod,
                VodId,
                "A & B <tag> \"q\" 'apos'\u0001",
                "Group",
                "https://logo.test/x?a=1&b=2",
                "/vod/" + PlaylistId + "/" + VodId.ToString("D"));

            var body = PlaylistRenderer.Render(Document("spark", PlaylistStreamType.Ts, [entry]), BaseUrl);

            Assert.Contains(
                "<webtv title=\"A &amp; B &lt;tag&gt; &quot;q&quot; &apos;apos&apos;\" " +
                "urlkey=\"0\" url=\"https://media.example:8443/vod/" + PlaylistId + "/" +
                VodId.ToString("D") + "\" description=\"\" " +
                "iconsrc=\"https://logo.test/x?a=1&amp;b=2\" iconsrc_b=\"\" group=\"0\" type=\"0\" />",
                body,
                StringComparison.Ordinal);
            Assert.DoesNotContain("\u0001", body, StringComparison.Ordinal);
        }

        [Fact]
        public void StarLiveV5IsCompactJsonWithEmptyIconStringAndChannelArray()
        {
            var entry = Entry(
                PlaylistEntryKind.VideoStream,
                VideoId,
                "Name",
                "Group",
                logoUrl: null,
                "/live/" + PlaylistId + "/" + VideoId.ToString("D") + "/ts") with
            {
                EpgChannelId = null,
                Enigma2Sid = null,
                StreamType = PlaylistStreamType.Ts
            };

            var body = PlaylistRenderer.Render(
                Document("starlive_v5", PlaylistStreamType.Ts, [entry]),
                BaseUrl);

            Assert.Equal(
                "{\"iptvstreams_list\":{\"@version\":1,\"group\":{\"name\":\"IPTV\",\"channel\":[" +
                "{\"name\":\"Name\",\"icon\":\"\",\"stream_url\":\"https://media.example:8443/live/" +
                PlaylistId + "/" + VideoId.ToString("D") + "/ts\",\"stream_type\":0}]}}}",
                body);
        }

        [Theory]
        [InlineData("m3u", "#EXTM3U\r\n")]
        [InlineData("m3u_short", "#EXTM3U\r\n")]
        [InlineData("enigma2_oe16", "#NAME Fluxy IPTV\r\n")]
        [InlineData("dreambox_oe20", "#NAME Fluxy IPTV\r\n")]
        [InlineData("gigablue", "#NAME Fluxy IPTV\r\n")]
        [InlineData("octagon", "")]
        [InlineData("starlive_v3", "")]
        [InlineData("starlive_v4", "")]
        [InlineData("starlive_v5", "{\"iptvstreams_list\":{\"@version\":1,\"group\":{\"name\":\"IPTV\",\"channel\":[]}}}")]
        [InlineData("webtv_list", "[Webtv channel END]\r\n")]
        [InlineData("spark", "<?xml version=\"1.0\"?>\r\n<webtvs>\r\n</webtvs>\r\n")]
        [InlineData("gst", "")]
        [InlineData("ipset_cfg", "")]
        [InlineData("zorro", "<NETDBS_TXT_VER_1>\r\n")]
        public void EmptyContentStillEmitsTheFormatsValidEmptyBody(string slug, string expected)
        {
            var body = PlaylistRenderer.Render(
                Document(slug, PlaylistStreamType.Ts, entries: []),
                BaseUrl);

            Assert.Equal(expected, body);
        }

        private static string ExpectedGolden(string slug, string wire)
        {
            var v = "https://media.example:8443/live/" + PlaylistId + "/" + VideoId.ToString("D") + "/" + wire;
            var a = "https://media.example:8443/audio/" + PlaylistId + "/" + AudioId.ToString("D") + "/" + wire;
            var vo = "https://media.example:8443/vod/" + PlaylistId + "/" + VodId.ToString("D");
            var e = "https://media.example:8443/series/" + PlaylistId + "/" + EpisodeId.ToString("D");
            var ve = v.Replace(":", "%3A", StringComparison.Ordinal);
            var ae = a.Replace(":", "%3A", StringComparison.Ordinal);
            var voe = vo.Replace(":", "%3A", StringComparison.Ordinal);
            var ee = e.Replace(":", "%3A", StringComparison.Ordinal);

            switch (slug)
            {
                case "m3u":
                    return "#EXTM3U\r\n" +
                        "#EXTINF:-1 tvg-id=\"epg-abc\" tvg-name=\"Video One\" tvg-logo=\"https://logo.test/v.png\" group-title=\"News\",Video One\r\n" + v + "\r\n" +
                        "#EXTINF:-1 tvg-id=\"\" tvg-name=\"Audio One\" tvg-logo=\"https://logo.test/a.png\" group-title=\"Radio\",Audio One\r\n" + a + "\r\n" +
                        "#EXTINF:-1 tvg-id=\"\" tvg-name=\"Film One\" tvg-logo=\"https://logo.test/f.jpg\" group-title=\"Movies\",Film One\r\n" + vo + "\r\n" +
                        "#EXTINF:-1 tvg-id=\"\" tvg-name=\"Series One S01E02\" tvg-logo=\"https://logo.test/s.jpg\" group-title=\"Series\",Series One S01E02\r\n" + e + "\r\n";

                case "m3u_short":
                    return "#EXTM3U\r\n" +
                        "#EXTINF:-1,Video One\r\n" + v + "\r\n" +
                        "#EXTINF:-1,Audio One\r\n" + a + "\r\n" +
                        "#EXTINF:-1,Film One\r\n" + vo + "\r\n" +
                        "#EXTINF:-1,Series One S01E02\r\n" + e + "\r\n";

                case "enigma2_oe16":
                    return "#NAME Fluxy IPTV\r\n" +
                        "#SERVICE 4097" + StoredSid + ve + "\r\n#DESCRIPTION Video One\r\n" +
                        "#SERVICE 4097" + DefaultSid + ae + "\r\n#DESCRIPTION Audio One\r\n" +
                        "#SERVICE 4097" + DefaultSid + voe + "\r\n#DESCRIPTION Film One\r\n" +
                        "#SERVICE 4097" + DefaultSid + ee + "\r\n#DESCRIPTION Series One S01E02\r\n";

                case "dreambox_oe20":
                    return "#NAME Fluxy IPTV\r\n" +
                        "#SERVICE 1" + StoredSid + ve + "\r\n#DESCRIPTION Video One\r\n" +
                        "#SERVICE 1" + DefaultSid + ae + "\r\n#DESCRIPTION Audio One\r\n" +
                        "#SERVICE 4097" + DefaultSid + voe + "\r\n#DESCRIPTION Film One\r\n" +
                        "#SERVICE 4097" + DefaultSid + ee + "\r\n#DESCRIPTION Series One S01E02\r\n";

                case "gigablue":
                    return "#NAME Fluxy IPTV\r\n" +
                        "#SERVICE 4097" + DefaultSid + ve + "\r\n#DESCRIPTION Video One\r\n" +
                        "#SERVICE 4097" + DefaultSid + ae + "\r\n#DESCRIPTION Audio One\r\n" +
                        "#SERVICE 4097" + DefaultSid + voe + "\r\n#DESCRIPTION Film One\r\n" +
                        "#SERVICE 4097" + DefaultSid + ee + "\r\n#DESCRIPTION Series One S01E02\r\n";

                case "octagon":
                    return "[TITLE]\r\nVideo One\r\n[URL]\r\n" + v + "\r\n[DESCRIPTION]\r\nIPTV\r\n[TYPE]\r\nLive\r\n" +
                        "[TITLE]\r\nAudio One\r\n[URL]\r\n" + a + "\r\n[DESCRIPTION]\r\nIPTV\r\n[TYPE]\r\nLive\r\n" +
                        "[TITLE]\r\nFilm One\r\n[URL]\r\n" + vo + "\r\n[DESCRIPTION]\r\nIPTV\r\n[TYPE]\r\nLive\r\n" +
                        "[TITLE]\r\nSeries One S01E02\r\n[URL]\r\n" + e + "\r\n[DESCRIPTION]\r\nIPTV\r\n[TYPE]\r\nLive\r\n";

                case "starlive_v3":
                    return "Video One," + v + "\r\n" +
                        "Audio One," + a + "\r\n" +
                        "Film One," + vo + "\r\n" +
                        "Series One S01E02," + e + "\r\n";

                case "starlive_v4":
                    return "Video One " + v + "\r\n" +
                        "Audio One " + a + "\r\n" +
                        "Film One " + vo + "\r\n" +
                        "Series One S01E02 " + e + "\r\n";

                case "starlive_v5":
                    return "{\"iptvstreams_list\":{\"@version\":1,\"group\":{\"name\":\"IPTV\",\"channel\":[" +
                        "{\"name\":\"Video One\",\"icon\":\"https://logo.test/v.png\",\"stream_url\":\"" + v + "\",\"stream_type\":0}," +
                        "{\"name\":\"Audio One\",\"icon\":\"https://logo.test/a.png\",\"stream_url\":\"" + a + "\",\"stream_type\":0}," +
                        "{\"name\":\"Film One\",\"icon\":\"https://logo.test/f.jpg\",\"stream_url\":\"" + vo + "\",\"stream_type\":0}," +
                        "{\"name\":\"Series One S01E02\",\"icon\":\"https://logo.test/s.jpg\",\"stream_url\":\"" + e + "\",\"stream_type\":0}" +
                        "]}}}";

                case "webtv_list":
                    return "Channel name:Video One\r\nURL:" + v + "\r\n" +
                        "Channel name:Audio One\r\nURL:" + a + "\r\n" +
                        "Channel name:Film One\r\nURL:" + vo + "\r\n" +
                        "Channel name:Series One S01E02\r\nURL:" + e + "\r\n" +
                        "[Webtv channel END]\r\n";

                case "spark":
                    return "<?xml version=\"1.0\"?>\r\n<webtvs>\r\n" +
                        "<webtv title=\"Video One\" urlkey=\"0\" url=\"" + v + "\" description=\"\" iconsrc=\"https://logo.test/v.png\" iconsrc_b=\"\" group=\"0\" type=\"0\" />\r\n" +
                        "<webtv title=\"Audio One\" urlkey=\"0\" url=\"" + a + "\" description=\"\" iconsrc=\"https://logo.test/a.png\" iconsrc_b=\"\" group=\"0\" type=\"0\" />\r\n" +
                        "<webtv title=\"Film One\" urlkey=\"0\" url=\"" + vo + "\" description=\"\" iconsrc=\"https://logo.test/f.jpg\" iconsrc_b=\"\" group=\"0\" type=\"0\" />\r\n" +
                        "<webtv title=\"Series One S01E02\" urlkey=\"0\" url=\"" + e + "\" description=\"\" iconsrc=\"https://logo.test/s.jpg\" iconsrc_b=\"\" group=\"0\" type=\"0\" />\r\n" +
                        "</webtvs>\r\n";

                case "gst":
                    return "I: " + v + " Video One\r\n" +
                        "I: " + a + " Audio One\r\n" +
                        "I: " + vo + " Film One\r\n" +
                        "I: " + e + " Series One S01E02\r\n";

                case "ipset_cfg":
                    return "IPTV: { Video One } { " + v + " }\r\n" +
                        "IPTV: { Audio One } { " + a + " }\r\n" +
                        "IPTV: { Film One } { " + vo + " }\r\n" +
                        "IPTV: { Series One S01E02 } { " + e + " }\r\n";

                case "zorro":
                    return "<NETDBS_TXT_VER_1>\r\n" +
                        "IPTV: { Video One } { " + v + " } -HIDE_URL\r\n" +
                        "IPTV: { Audio One } { " + a + " } -HIDE_URL\r\n" +
                        "IPTV: { Film One } { " + vo + " } -HIDE_URL\r\n" +
                        "IPTV: { Series One S01E02 } { " + e + " } -HIDE_URL\r\n";

                default:
                    throw new ArgumentOutOfRangeException(nameof(slug), slug, "Unknown slug.");
            }
        }

        private static PlaylistDocument Document(
            string slug,
            PlaylistStreamType streamType,
            IReadOnlyList<PlaylistEntry>? entries = null) => new()
            {
                PlaylistId = PlaylistId,
                Slug = slug,
                RequestedStreamType = streamType,
                Enigma2BouquetName = BouquetName,
                Entries = entries ?? DefaultEntries(streamType)
            };

        private static IReadOnlyList<PlaylistEntry> DefaultEntries(PlaylistStreamType streamType)
        {
            var wire = streamType is PlaylistStreamType.Ts ? "ts" : "hls";

            return
            [
                Entry(
                    PlaylistEntryKind.VideoStream,
                    VideoId,
                    "Video One",
                    "News",
                    "https://logo.test/v.png",
                    "/live/" + PlaylistId + "/" + VideoId.ToString("D") + "/" + wire) with
                {
                    EpgChannelId = "epg-abc",
                    Enigma2Sid = StoredSid,
                    StreamType = streamType
                },
                Entry(
                    PlaylistEntryKind.AudioStream,
                    AudioId,
                    "Audio One",
                    "Radio",
                    "https://logo.test/a.png",
                    "/audio/" + PlaylistId + "/" + AudioId.ToString("D") + "/" + wire) with
                {
                    StreamType = streamType
                },
                Entry(
                    PlaylistEntryKind.Vod,
                    VodId,
                    "Film One",
                    "Movies",
                    "https://logo.test/f.jpg",
                    "/vod/" + PlaylistId + "/" + VodId.ToString("D")),
                Entry(
                    PlaylistEntryKind.Episode,
                    EpisodeId,
                    "Series One S01E02",
                    "Series",
                    "https://logo.test/s.jpg",
                    "/series/" + PlaylistId + "/" + EpisodeId.ToString("D")) with
                {
                    SeasonNumber = 1,
                    EpisodeNumber = 2
                }
            ];
        }

        private static PlaylistEntry Entry(
            PlaylistEntryKind kind,
            Guid contentId,
            string name,
            string category,
            string? logoUrl,
            string relativeLinkPath) => new()
            {
                Kind = kind,
                ContentId = contentId,
                Name = name,
                Category = category,
                LogoUrl = logoUrl,
                RelativeLinkPath = relativeLinkPath
            };
    }
}
