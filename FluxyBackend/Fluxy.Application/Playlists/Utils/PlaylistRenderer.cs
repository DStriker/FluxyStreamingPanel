using System.Text;
using System.Text.Json;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Utils;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Renders a built playlist document into the exact body of one catalog format.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The method is keyed by the document's canonical slug and follows the consolidated catalog
    /// table exactly: the header, record, footer, line-ending, escaping and empty-content body
    /// of every one of the fourteen formats. All formats emit all four content kinds. Records
    /// use CRLF line endings; <c>starlive_v5</c> is compact JSON with no line breaks.
    /// </para>
    /// <para>
    /// All links are absolute: the document's relative link path is prefixed with the request's
    /// base URL. No source URL, restream value, active source, transcoding/server reference or
    /// secret exists on the document, so none can reach the rendered body.
    /// </para>
    /// </remarks>
    public static class PlaylistRenderer
    {
        /// <summary>The Enigma2 service reference used when a stream stores none.</summary>
        public const string DefaultEnigma2Sid = ":0:1:0:0:0:0:0:0:0:";

        private const string Crlf = "\r\n";

        /// <summary>Renders one document in its catalog format, with absolute links.</summary>
        /// <param name="document">Document built for the request.</param>
        /// <param name="baseUrl">Resolved public base URL (<c>scheme://authority</c>).</param>
        public static string Render(PlaylistDocument document, string baseUrl)
        {
            var builder = new StringBuilder();
            var urlBase = baseUrl.TrimEnd('/');

            switch (document.Slug)
            {
                case "m3u":
                    RenderM3u(builder, document, urlBase, shortForm: false);
                    break;
                case "m3u_short":
                    RenderM3u(builder, document, urlBase, shortForm: true);
                    break;
                case "enigma2_oe16":
                    RenderEnigma2(builder, document, urlBase, Enigma2Variant.Oe16);
                    break;
                case "dreambox_oe20":
                    RenderEnigma2(builder, document, urlBase, Enigma2Variant.Dreambox);
                    break;
                case "gigablue":
                    RenderEnigma2(builder, document, urlBase, Enigma2Variant.GigaBlue);
                    break;
                case "octagon":
                    RenderOctagon(builder, document, urlBase);
                    break;
                case "starlive_v3":
                    RenderStarLiveSimple(builder, document, urlBase, separatedBySpace: false);
                    break;
                case "starlive_v4":
                    RenderStarLiveSimple(builder, document, urlBase, separatedBySpace: true);
                    break;
                case "starlive_v5":
                    RenderStarLiveV5(builder, document, urlBase);
                    break;
                case "webtv_list":
                    RenderWebTvList(builder, document, urlBase);
                    break;
                case "spark":
                    RenderSpark(builder, document, urlBase);
                    break;
                case "gst":
                    RenderGst(builder, document, urlBase);
                    break;
                case "ipset_cfg":
                    RenderIpSet(builder, document, urlBase, hideUrl: false, withHeader: false);
                    break;
                case "zorro":
                    RenderIpSet(builder, document, urlBase, hideUrl: true, withHeader: true);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"The playlist renderer has no body for the format '{document.Slug}'.");
            }

            return builder.ToString();
        }

        private static string Url(string urlBase, PlaylistEntry entry)
            => urlBase + entry.RelativeLinkPath;

        private static string Sid(PlaylistEntry entry)
            => string.IsNullOrWhiteSpace(entry.Enigma2Sid) ? DefaultEnigma2Sid : entry.Enigma2Sid;

        private static string Enigma2Url(string url) => url.Replace(":", "%3A");

        private static void RenderM3u(
            StringBuilder builder,
            PlaylistDocument document,
            string urlBase,
            bool shortForm)
        {
            builder.Append("#EXTM3U").Append(Crlf);

            foreach (var entry in document.Entries)
            {
                if (shortForm)
                {
                    builder.Append("#EXTINF:-1,").Append(entry.Name).Append(Crlf)
                        .Append(Url(urlBase, entry)).Append(Crlf);
                    continue;
                }

                builder.Append("#EXTINF:-1 tvg-id=\"")
                    .Append(PlaylistText.EscapeM3uAttribute(entry.EpgChannelId))
                    .Append("\" tvg-name=\"")
                    .Append(PlaylistText.EscapeM3uAttribute(entry.Name))
                    .Append("\" tvg-logo=\"")
                    .Append(PlaylistText.EscapeM3uAttribute(entry.LogoUrl))
                    .Append("\" group-title=\"")
                    .Append(PlaylistText.EscapeM3uAttribute(entry.Category))
                    .Append("\",")
                    .Append(entry.Name)
                    .Append(Crlf)
                    .Append(Url(urlBase, entry))
                    .Append(Crlf);
            }
        }

        private static void RenderEnigma2(
            StringBuilder builder,
            PlaylistDocument document,
            string urlBase,
            Enigma2Variant variant)
        {
            builder.Append("#NAME ").Append(document.Enigma2BouquetName).Append(Crlf);

            foreach (var entry in document.Entries)
            {
                var service = variant switch
                {
                    Enigma2Variant.Oe16 => "4097" + Sid(entry),
                    Enigma2Variant.Dreambox => IsLiveStream(entry) ? "1" + Sid(entry) : "4097" + Sid(entry),
                    Enigma2Variant.GigaBlue => "4097:0:1:0:0:0:0:0:0:0:",
                    _ => throw new InvalidOperationException("Unknown Enigma2 variant.")
                };

                builder.Append("#SERVICE ")
                    .Append(service)
                    .Append(Enigma2Url(Url(urlBase, entry)))
                    .Append(Crlf)
                    .Append("#DESCRIPTION ")
                    .Append(entry.Name)
                    .Append(Crlf);
            }
        }

        private static bool IsLiveStream(PlaylistEntry entry)
            => entry.Kind is PlaylistEntryKind.VideoStream or PlaylistEntryKind.AudioStream;

        private static void RenderOctagon(StringBuilder builder, PlaylistDocument document, string urlBase)
        {
            foreach (var entry in document.Entries)
            {
                builder.Append("[TITLE]").Append(Crlf)
                    .Append(entry.Name).Append(Crlf)
                    .Append("[URL]").Append(Crlf)
                    .Append(Url(urlBase, entry)).Append(Crlf)
                    .Append("[DESCRIPTION]").Append(Crlf)
                    .Append("IPTV").Append(Crlf)
                    .Append("[TYPE]").Append(Crlf)
                    .Append("Live").Append(Crlf);
            }
        }

        private static void RenderStarLiveSimple(
            StringBuilder builder,
            PlaylistDocument document,
            string urlBase,
            bool separatedBySpace)
        {
            foreach (var entry in document.Entries)
            {
                builder.Append(entry.Name)
                    .Append(separatedBySpace ? ' ' : ',')
                    .Append(Url(urlBase, entry))
                    .Append(Crlf);
            }
        }

        private static void RenderStarLiveV5(StringBuilder builder, PlaylistDocument document, string urlBase)
        {
            var channels = document.Entries
                .Select(entry => new
                {
                    name = entry.Name,
                    icon = entry.LogoUrl ?? string.Empty,
                    stream_url = Url(urlBase, entry),
                    stream_type = 0
                })
                .ToList();

            // The wire key is "@version"; a dictionary carries that literal key exactly, while the
            // channel records stay plain anonymous objects serialized with their declared names.
            var body = new Dictionary<string, object?>
            {
                ["iptvstreams_list"] = new Dictionary<string, object?>
                {
                    ["@version"] = 1,
                    ["group"] = new Dictionary<string, object?>
                    {
                        ["name"] = "IPTV",
                        ["channel"] = channels
                    }
                }
            };

            builder.Append(JsonSerializer.Serialize(body));
        }

        private static void RenderWebTvList(StringBuilder builder, PlaylistDocument document, string urlBase)
        {
            foreach (var entry in document.Entries)
            {
                builder.Append("Channel name:").Append(entry.Name).Append(Crlf)
                    .Append("URL:").Append(Url(urlBase, entry)).Append(Crlf);
            }

            builder.Append("[Webtv channel END]").Append(Crlf);
        }

        private static void RenderSpark(StringBuilder builder, PlaylistDocument document, string urlBase)
        {
            builder.Append("<?xml version=\"1.0\"?>").Append(Crlf)
                .Append("<webtvs>").Append(Crlf);

            foreach (var entry in document.Entries)
            {
                builder.Append("<webtv title=\"")
                    .Append(PlaylistText.EscapeXmlAttribute(entry.Name))
                    .Append("\" urlkey=\"0\" url=\"")
                    .Append(PlaylistText.EscapeXmlAttribute(Url(urlBase, entry)))
                    .Append("\" description=\"\" iconsrc=\"")
                    .Append(PlaylistText.EscapeXmlAttribute(entry.LogoUrl))
                    .Append("\" iconsrc_b=\"\" group=\"0\" type=\"0\" />")
                    .Append(Crlf);
            }

            builder.Append("</webtvs>").Append(Crlf);
        }

        private static void RenderGst(StringBuilder builder, PlaylistDocument document, string urlBase)
        {
            foreach (var entry in document.Entries)
            {
                builder.Append("I: ").Append(Url(urlBase, entry)).Append(' ').Append(entry.Name).Append(Crlf);
            }
        }

        private static void RenderIpSet(
            StringBuilder builder,
            PlaylistDocument document,
            string urlBase,
            bool hideUrl,
            bool withHeader)
        {
            if (withHeader)
            {
                builder.Append("<NETDBS_TXT_VER_1>").Append(Crlf);
            }

            foreach (var entry in document.Entries)
            {
                builder.Append("IPTV: { ").Append(entry.Name).Append(" } { ")
                    .Append(Url(urlBase, entry)).Append(" }");

                if (hideUrl)
                {
                    builder.Append(" -HIDE_URL");
                }

                builder.Append(Crlf);
            }
        }

        private enum Enigma2Variant
        {
            Oe16,
            Dreambox,
            GigaBlue
        }
    }
}
