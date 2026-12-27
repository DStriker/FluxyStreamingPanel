using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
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
    /// sanitized <c>epg_channel_key</c> and sorted ordinal, so two selected streams sharing a key
    /// across sources merge under one channel id. Channel metadata that came from stream JSON -
    /// the key, display names and logo URL - is sanitized by the same rule so a stored row cannot
    /// make the writer throw; a key that is emptied by that sanitization falls back to a
    /// deterministic valid id. Display names are the distinct non-blank stream names sorted
    /// ordinal, falling back to the channel id; one icon uses the ordinal-smallest non-blank
    /// logo. Programmes are ordered by channel id, start instant and row id, and their dates are
    /// UTC <c>yyyyMMddHHmmss +0000</c>.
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
        public static string Write(
            IReadOnlyList<EpgGuideChannelRow> channelRows,
            IReadOnlyList<EpgData> programmes,
            string? serviceName)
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

                WriteChannels(writer, channelRows);
                WriteProgrammes(writer, programmes);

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
            IReadOnlyList<EpgGuideChannelRow> channelRows)
        {
            var groups = channelRows
                .Select(row => new
                {
                    Row = row,
                    ChannelId = ResolveChannelId(row.ChannelKey)
                })
                .GroupBy(item => item.ChannelId, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                writer.WriteStartElement("channel");
                writer.WriteAttributeString("id", group.Key);

                var displayNames = group
                    .Select(item => SanitizeMetadata(item.Row.StreamName))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();

                if (displayNames.Count == 0)
                {
                    displayNames.Add(group.Key);
                }

                foreach (var displayName in displayNames)
                {
                    writer.WriteElementString("display-name", displayName);
                }

                var logo = group
                    .Select(item => SanitizeMetadata(item.Row.LogoUrl))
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
        /// Resolves the channel id used in the document: the key sanitized of XML-invalid
        /// characters, or a deterministic valid fallback when sanitization empties it.
        /// </summary>
        private static string ResolveChannelId(string? channelKey)
        {
            var sanitized = SanitizeMetadata(channelKey);

            if (!string.IsNullOrWhiteSpace(sanitized))
            {
                return sanitized;
            }

            // The raw key still identifies the channel for the fallback, so two different
            // invalid-only keys do not collapse into the same emitted id and the result is stable.
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(channelKey ?? string.Empty));

            return "channel-" + Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
        }

        /// <summary>
        /// Removes characters XML 1.0 does not allow (control characters except tab/CR/LF and
        /// lone surrogate halves) so channel metadata from stream JSON cannot make the writer
        /// throw or emit invalid XML.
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
            IReadOnlyList<EpgData> programmes)
        {
            foreach (var programme in programmes
                .OrderBy(row => row.ChannelId, StringComparer.Ordinal)
                .ThenBy(row => row.StartDate.UtcDateTime)
                .ThenBy(row => row.Id))
            {
                writer.WriteStartElement("programme");
                writer.WriteAttributeString("start", FormatUtc(programme.StartDate));
                writer.WriteAttributeString("stop", FormatUtc(programme.EndDate));
                writer.WriteAttributeString("channel", programme.ChannelId);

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
