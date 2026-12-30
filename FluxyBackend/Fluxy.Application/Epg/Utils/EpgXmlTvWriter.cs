using System.Globalization;
using System.Text;
using System.Xml;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Rows;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// Writes the deterministic XMLTV document the public guide endpoint serves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The document starts with a literal UTF-8 declaration and the XMLTV DOCTYPE, then the root
    /// <c>tv</c> with <c>generator-info-name</c> set to the panel's configured service name
    /// (falling back to <see cref="FallbackGenerator"/> only when the supplied name is null,
    /// blank or empty after XML sanitization). Every element, attribute and text value is written
    /// through <see cref="XmlWriter"/>, so escaping is the writer's job rather than this class's.
    /// Newlines in a description are entitized so they survive a parse round trip; the writer
    /// never normalizes them.
    /// </para>
    /// <para>
    /// The service name is sanitized of characters XML 1.0 does not allow (control characters
    /// and lone surrogates) so a stored settings value cannot make the writer throw; valid
    /// characters such as ampersands, angle brackets, quotes, apostrophes and Cyrillic are
    /// escaped or preserved by <see cref="XmlWriter"/> as usual. Channels are grouped by the
    /// exact ordinal <c>(source_id, raw epg_channel_key)</c> pair, never by raw key alone: each
    /// pair emits one channel whose id is resolved through <see cref="IEpgChannelIdResolver"/> of
    /// that pair, so two
    /// sources sharing a key stay two channels while multiple streams naming the same pair merge
    /// their display names and logo. The emitted hashed id is always valid XML even when the raw
    /// key contains XML-invalid characters; channel display names and logo metadata from stream
    /// JSON are sanitized of characters XML 1.0 does not allow so a stored row cannot make the
    /// writer throw. Display names are the distinct non-blank stream names sorted ordinal,
    /// falling back to the emitted channel id; one icon uses the ordinal-smallest non-blank logo.
    /// Channels are ordered ordinal by emitted id; programmes are ordered ordinal by their
    /// emitted channel id, then start instant and row id, and their dates are UTC
    /// <c>yyyyMMddHHmmss +0000</c>. The hashed id is resolved once per distinct configured pair
    /// for this write and reused for its programmes; a programme pair with no matching channel
    /// row still falls back to the same helper without adding a channel.
    /// </para>
    /// </remarks>
    public static class EpgXmlTvWriter
    {
        /// <summary>The literal XML declaration.</summary>
        public const string Declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>";

        /// <summary>
        /// The generator attribute used only when the supplied service name is null, blank or
        /// empty after XML sanitization.
        /// </summary>
        public const string FallbackGenerator = "Fluxy";

        /// <summary>
        /// Writes one XMLTV document for the selected channel rows, their programmes and the
        /// panel service name.
        /// </summary>
        /// <param name="channelRows">One row per configured video stream.</param>
        /// <param name="programmes">Programme rows already restricted to the selected mappings.</param>
        /// <param name="serviceName">
        /// Panel service name for <c>generator-info-name</c>; sanitized before writing and
        /// replaced by <see cref="FallbackGenerator"/> when null/blank/empty after sanitization.
        /// </param>
        /// <param name="channelIds">
        /// Shared cached resolver of every emitted channel id; production callers inject the
        /// singleton rather than computing ids directly.
        /// </param>
        public static string Write(
            IReadOnlyList<EpgGuideChannelRow> channelRows,
            IReadOnlyList<EpgData> programmes,
            string? serviceName,
            IEpgChannelIdResolver channelIds)
        {
            var builder = new StringBuilder();
            builder.Append(Declaration).Append('\n');

            var settings = new XmlWriterSettings
            {
                OmitXmlDeclaration = true,
                Indent = true,
                IndentChars = "  ",
                NewLineChars = "\n",
                NewLineHandling = NewLineHandling.Entitize,
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                CloseOutput = false
            };

            using var stringWriter = new StringWriter(builder, CultureInfo.InvariantCulture)
            {
                NewLine = "\n"
            };

            using (var writer = XmlWriter.Create(stringWriter, settings))
            {
                writer.WriteDocType("tv", null, "xmltv.dtd", null);
                writer.WriteStartElement("tv");
                writer.WriteAttributeString("generator-info-name", ResolveGenerator(serviceName));

                var resolvedIds = new Dictionary<(Guid SourceId, string ChannelKey), string>();
                WriteChannels(writer, channelRows, channelIds, resolvedIds);
                WriteProgrammes(writer, programmes, channelIds, resolvedIds);

                writer.WriteEndElement();
            }

            return builder.ToString();
        }

        /// <summary>
        /// Resolves the root <c>generator-info-name</c>: the configured service name sanitized of
        /// XML-invalid characters, falling back when null, blank or emptied by sanitization.
        /// </summary>
        private static string ResolveGenerator(string? serviceName)
        {
            var sanitized = SanitizeMetadata(serviceName);

            return string.IsNullOrWhiteSpace(sanitized) ? FallbackGenerator : sanitized;
        }

        private static void WriteChannels(
            XmlWriter writer,
            IReadOnlyList<EpgGuideChannelRow> channelRows,
            IEpgChannelIdResolver resolver,
            Dictionary<(Guid SourceId, string ChannelKey), string> channelIds)
        {
            var groups = channelRows
                .GroupBy(row => (row.SourceId, row.ChannelKey))
                .Select(group => new
                {
                    Key = group.Key,
                    ChannelId = resolver.Resolve(group.Key.SourceId, group.Key.ChannelKey),
                    Rows = group.ToList()
                })
                .OrderBy(group => group.ChannelId, StringComparer.Ordinal)
                .ToList();

            foreach (var group in groups)
            {
                channelIds[group.Key] = group.ChannelId;

                writer.WriteStartElement("channel");
                writer.WriteAttributeString("id", group.ChannelId);

                var displayNames = group.Rows
                    .Select(row => SanitizeMetadata(row.StreamName))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();

                if (displayNames.Count == 0)
                {
                    displayNames.Add(group.ChannelId);
                }

                foreach (var displayName in displayNames)
                {
                    writer.WriteElementString("display-name", displayName);
                }

                var logo = group.Rows
                    .Select(row => SanitizeMetadata(row.LogoUrl))
                    .Where(url => !string.IsNullOrWhiteSpace(url))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(url => url, StringComparer.Ordinal)
                    .FirstOrDefault();

                if (logo is not null)
                {
                    writer.WriteStartElement("icon");
                    writer.WriteAttributeString("src", logo);
                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
            }
        }

        /// <summary>
        /// Removes characters XML 1.0 does not allow (control characters except tab/CR/LF and
        /// lone surrogate halves) so display-name/icon metadata and the generator name cannot
        /// make the writer throw or emit invalid XML.
        /// </summary>
        private static string SanitizeMetadata(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(value.Length);

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];

                if (char.IsHighSurrogate(character))
                {
                    if (index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                    {
                        builder.Append(character).Append(value[index + 1]);
                        index++;
                    }

                    continue;
                }

                if (char.IsLowSurrogate(character))
                {
                    continue;
                }

                if (character is '\t' or '\n' or '\r'
                    || (character >= '\u0020' && character <= '\uD7FF')
                    || (character >= '\uE000' && character <= '\uFFFD'))
                {
                    builder.Append(character);
                }
            }

            return builder.ToString();
        }

        private static void WriteProgrammes(
            XmlWriter writer,
            IReadOnlyList<EpgData> programmes,
            IEpgChannelIdResolver resolver,
            Dictionary<(Guid SourceId, string ChannelKey), string> channelIds)
        {
            var ordered = programmes
                .Select(programme => new
                {
                    Programme = programme,
                    ChannelId = ResolveProgrammeChannelId(
                        channelIds,
                        resolver,
                        programme.SourceId,
                        programme.ChannelId)
                })
                .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                .ThenBy(item => item.Programme.StartDate.UtcDateTime)
                .ThenBy(item => item.Programme.Id);

            foreach (var item in ordered)
            {
                var programme = item.Programme;

                writer.WriteStartElement("programme");
                writer.WriteAttributeString("start", FormatUtc(programme.StartDate));
                writer.WriteAttributeString("stop", FormatUtc(programme.EndDate));
                writer.WriteAttributeString("channel", item.ChannelId);

                writer.WriteStartElement("title");
                if (programme.Language is not null)
                {
                    writer.WriteAttributeString("lang", programme.Language);
                }

                WriteText(writer, programme.Title);
                writer.WriteEndElement();

                if (!string.IsNullOrEmpty(programme.Description))
                {
                    writer.WriteStartElement("desc");
                    if (programme.Language is not null)
                    {
                        writer.WriteAttributeString("lang", programme.Language);
                    }

                    WriteText(writer, programme.Description);
                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
            }
        }

        /// <summary>
        /// Resolves one programme's emitted channel id from the write-local pair map, computing
        /// and remembering the hash on a miss so unmatched programme pairs still keep the same
        /// helper behaviour without adding a channel element.
        /// </summary>
        private static string ResolveProgrammeChannelId(
            Dictionary<(Guid SourceId, string ChannelKey), string> channelIds,
            IEpgChannelIdResolver resolver,
            Guid sourceId,
            string channelKey)
        {
            var pair = (sourceId, channelKey);

            if (channelIds.TryGetValue(pair, out var channelId))
            {
                return channelId;
            }

            channelId = resolver.Resolve(sourceId, channelKey);
            channelIds[pair] = channelId;
            return channelId;
        }

        /// <summary>
        /// Writes text through <see cref="XmlWriter"/> while entitizing carriage returns and
        /// line feeds so a description's newlines survive an XML parse round trip unchanged.
        /// </summary>
        /// <remarks>
        /// <c>NewLineHandling.Entitize</c> entitizes attribute values, not element text; a raw
        /// carriage return in element text is normalized to a line feed by any XML parser. The
        /// writer therefore splits only on those two characters and asks <see cref="XmlWriter"/>
        /// for character entities, leaving all other escaping (which <c>WriteString</c> applies)
        /// in the writer's hands.
        /// </remarks>
        private static void WriteText(XmlWriter writer, string value)
        {
            var start = 0;

            for (var index = 0; index < value.Length; index++)
            {
                if (value[index] is not ('\r' or '\n'))
                {
                    continue;
                }

                if (index > start)
                {
                    writer.WriteString(value[start..index]);
                }

                writer.WriteCharEntity(value[index]);
                start = index + 1;
            }

            if (start < value.Length)
            {
                writer.WriteString(value[start..]);
            }
        }

        private static string FormatUtc(DateTimeOffset value)
            => value.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";
    }
}
