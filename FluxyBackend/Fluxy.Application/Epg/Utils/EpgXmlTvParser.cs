using System.Globalization;
using System.Text;
using System.Xml;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// Parses decoded XMLTV text transiently into programme rows under the domain's safety and
    /// value rules; the decoded text is never stored on the source.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reader is a streaming <see cref="XmlReader"/> with DTD processing ignored and no
    /// resolver: a standard XMLTV <c>SYSTEM</c> or <c>PUBLIC</c> DOCTYPE is accepted and its DTD
    /// is never validated, processed or expanded, so no entity is expanded or fetched. References
    /// to undeclared or DTD-declared entities (including external entities) still fail the whole
    /// source, even inside an ignored programme subtree. The root element must be <c>tv</c>;
    /// only direct-child <c>programme</c> elements are read and channel or unknown subtrees are
    /// skipped.
    /// </para>
    /// <para>
    /// Every direct-child programme increments the encountered count and is checked against the
    /// configured cap first, whether it is later stored, skipped or ignored. A blank or overlong
    /// channel attribute skips the row; a valid channel outside an optional allowed channel set
    /// is ignored and counted separately without title, description, date or row allocation, and
    /// without being counted as skipped. An allowed programme missing its required attributes,
    /// carrying an invalid date or start not before stop, or breaking a column limit is skipped
    /// and counted. Only the first <c>title</c> and first <c>desc</c> of an allowed programme are
    /// read; the title's newlines are collapsed to spaces, the description's newlines are kept.
    /// Encountering more programme elements than the configured cap fails the whole source.
    /// </para>
    /// </remarks>
    public static class EpgXmlTvParser
    {
        /// <summary>
        /// Parses one decoded XMLTV document.
        /// </summary>
        /// <param name="xmlText">Decoded XML text parsed transiently; never stored on the source.</param>
        /// <param name="sourceId">Source the resulting rows belong to.</param>
        /// <param name="maxProgrammes">
        /// Largest number of direct-child programme elements accepted, including skipped and
        /// ignored rows.
        /// </param>
        /// <param name="maxCharacters">Character cap enforced by the XML reader.</param>
        /// <param name="allowedChannels">
        /// Optional exact channel set to keep (ordinal comparison, after trimming the channel
        /// attribute). Null keeps every valid-channel programme; an empty set ignores all of
        /// them. The service always passes a set.
        /// </param>
        public static EpgXmlTvParseResult Parse(
            string xmlText,
            Guid sourceId,
            int maxProgrammes,
            long maxCharacters,
            IReadOnlySet<string>? allowedChannels = null)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                MaxCharactersInDocument = maxCharacters
            };

            var programmes = new List<EpgData>();
            var skipped = 0;
            var ignored = 0;
            var encountered = 0;

            try
            {
                using var textReader = new StringReader(xmlText);
                using var reader = XmlReader.Create(textReader, settings);

                if (!ReadToRoot(reader))
                {
                    return Failed(EpgRefreshFailure.InvalidXml);
                }

                if (reader.Depth != 0
                    || reader.NodeType != XmlNodeType.Element
                    || !reader.LocalName.Equals("tv", StringComparison.Ordinal))
                {
                    return Failed(EpgRefreshFailure.InvalidXml);
                }

                var rootDepth = reader.Depth;

                if (reader.IsEmptyElement)
                {
                    // Drain the rest of the document so malformed trailing content is still
                    // rejected; a valid document simply ends here.
                    return DrainAndSucceed(reader, programmes, skipped, ignored);
                }

                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rootDepth)
                    {
                        break;
                    }

                    if (reader.NodeType != XmlNodeType.Element || reader.Depth != rootDepth + 1)
                    {
                        continue;
                    }

                    if (!reader.LocalName.Equals("programme", StringComparison.Ordinal))
                    {
                        SkipElement(reader);
                        continue;
                    }

                    encountered++;

                    if (encountered > maxProgrammes)
                    {
                        return Failed(EpgRefreshFailure.TooManyProgrammes);
                    }

                    var channel = reader.GetAttribute("channel")?.Trim() ?? string.Empty;

                    if (channel.Length == 0
                        || channel.Length > EpgDataLimits.ChannelIdMaxLength)
                    {
                        skipped++;
                        SkipElement(reader);
                        continue;
                    }

                    if (allowedChannels is not null && !allowedChannels.Contains(channel))
                    {
                        ignored++;
                        SkipElement(reader);
                        continue;
                    }

                    var programme = ReadProgramme(reader, sourceId, channel, ref skipped);

                    if (programme is not null)
                    {
                        programmes.Add(programme);
                    }
                }

                return DrainAndSucceed(reader, programmes, skipped, ignored);
            }
            catch (XmlException)
            {
                return Failed(EpgRefreshFailure.InvalidXml);
            }
        }

        private static EpgXmlTvParseResult Failed(EpgRefreshFailure failure)
            => new()
            {
                Succeeded = false,
                Failure = failure,
                Programmes = [],
                SkippedCount = 0,
                IgnoredCount = 0
            };

        /// <summary>
        /// Advances to the first element at the document root, ignoring the declaration and
        /// whitespace. Returns false when no root element exists.
        /// </summary>
        private static bool ReadToRoot(XmlReader reader)
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    return true;
                }

                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA
                    && !string.IsNullOrWhiteSpace(reader.Value))
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Reads the remainder of the document after the root element so a second root or
        /// malformed trailing content is rejected rather than silently ignored.
        /// </summary>
        private static EpgXmlTvParseResult DrainAndSucceed(
            XmlReader reader,
            IReadOnlyList<EpgData> programmes,
            int skipped,
            int ignored)
        {
            while (reader.Read())
            {
                if (reader.NodeType is XmlNodeType.Element
                    || (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA
                        && !string.IsNullOrWhiteSpace(reader.Value)))
                {
                    return Failed(EpgRefreshFailure.InvalidXml);
                }
            }

            return new EpgXmlTvParseResult
            {
                Succeeded = true,
                Programmes = programmes,
                SkippedCount = skipped,
                IgnoredCount = ignored
            };
        }

        private static EpgData? ReadProgramme(
            XmlReader reader,
            Guid sourceId,
            string channel,
            ref int skipped)
        {
            var startRaw = reader.GetAttribute("start");
            var stopRaw = reader.GetAttribute("stop");

            string? titleRaw = null;
            string? titleLanguageRaw = null;
            var titleSeen = false;
            string? descriptionRaw = null;
            string? descriptionLanguageRaw = null;
            var descriptionSeen = false;

            if (!reader.IsEmptyElement)
            {
                var depth = reader.Depth;

                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
                    {
                        break;
                    }

                    if (reader.NodeType != XmlNodeType.Element || reader.Depth != depth + 1)
                    {
                        continue;
                    }

                    if (reader.LocalName.Equals("title", StringComparison.Ordinal))
                    {
                        if (titleSeen)
                        {
                            SkipElement(reader);
                        }
                        else
                        {
                            titleSeen = true;
                            titleLanguageRaw = reader.GetAttribute("lang");
                            titleRaw = ReadElementText(reader);
                        }
                    }
                    else if (reader.LocalName.Equals("desc", StringComparison.Ordinal))
                    {
                        if (descriptionSeen)
                        {
                            SkipElement(reader);
                        }
                        else
                        {
                            descriptionSeen = true;
                            descriptionLanguageRaw = reader.GetAttribute("lang");
                            descriptionRaw = ReadElementText(reader);
                        }
                    }
                    else
                    {
                        SkipElement(reader);
                    }
                }
            }

            if (!TryParseDate(startRaw, out var start)
                || !TryParseDate(stopRaw, out var end)
                || end <= start)
            {
                skipped++;
                return null;
            }

            var title = NormalizeTitle(titleRaw);

            if (title.Length == 0 || title.Length > EpgDataLimits.TitleMaxLength)
            {
                skipped++;
                return null;
            }

            var titleLanguage = titleLanguageRaw?.Trim();
            var descriptionLanguage = descriptionLanguageRaw?.Trim();
            var language = !string.IsNullOrEmpty(titleLanguage)
                ? titleLanguage
                : string.IsNullOrEmpty(descriptionLanguage) ? null : descriptionLanguage;

            if (language is not null && language.Length > EpgDataLimits.LanguageMaxLength)
            {
                skipped++;
                return null;
            }

            var description = descriptionRaw?.Trim();
            if (description is { Length: 0 })
            {
                description = null;
            }

            return new EpgData
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channel,
                Title = title,
                Language = language,
                StartDate = start,
                EndDate = end,
                Description = description
            };
        }

        /// <summary>
        /// Collapses every newline sequence in a title to a single space and trims the result.
        /// </summary>
        private static string NormalizeTitle(string? raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            return raw
                .Replace("\r\n", " ", StringComparison.Ordinal)
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();
        }

        /// <summary>Reads the text content of one element and consumes its whole subtree.</summary>
        private static string ReadElementText(XmlReader reader)
        {
            if (reader.IsEmptyElement)
            {
                return string.Empty;
            }

            var depth = reader.Depth;
            var builder = new StringBuilder();

            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Text:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                    case XmlNodeType.CDATA:
                        builder.Append(reader.Value);
                        break;

                    case XmlNodeType.Element:
                        SkipElement(reader);
                        break;

                    case XmlNodeType.EndElement when reader.Depth == depth:
                        return builder.ToString();
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Consumes one element subtree, leaving the reader on its closing tag (or on the empty
        /// element's own start tag) so the caller's next <c>Read</c> moves to the sibling.
        /// </summary>
        private static void SkipElement(XmlReader reader)
        {
            if (reader.IsEmptyElement)
            {
                return;
            }

            var depth = reader.Depth;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Parses one XMLTV date/time: an initial digit prefix of length 8, 10, 12 or 14 and an
        /// optional numeric timezone offset, with no other suffix accepted.
        /// </summary>
        private static bool TryParseDate(string? raw, out DateTimeOffset value)
        {
            value = default;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var text = raw.Trim();
            var digits = 0;

            while (digits < text.Length && text[digits] is >= '0' and <= '9')
            {
                digits++;
            }

            if (digits is not (8 or 10 or 12 or 14))
            {
                return false;
            }

            if (!TryReadDigits(text, 0, 4, out var year)
                || !TryReadDigits(text, 4, 2, out var month)
                || !TryReadDigits(text, 6, 2, out var day))
            {
                return false;
            }

            var hour = 0;
            var minute = 0;
            var second = 0;

            if (digits >= 10 && !TryReadDigits(text, 8, 2, out hour))
            {
                return false;
            }

            if (digits >= 12 && !TryReadDigits(text, 10, 2, out minute))
            {
                return false;
            }

            if (digits >= 14 && !TryReadDigits(text, 12, 2, out second))
            {
                return false;
            }

            var suffix = text[digits..].Trim();
            var offset = TimeSpan.Zero;

            if (suffix.Length > 0)
            {
                var sign = suffix[0];

                if (sign is not ('+' or '-'))
                {
                    return false;
                }

                var body = suffix[1..];
                int offsetHours;
                int offsetMinutes;

                if (body.Length == 4)
                {
                    if (!TryReadDigits(body, 0, 2, out offsetHours)
                        || !TryReadDigits(body, 2, 2, out offsetMinutes))
                    {
                        return false;
                    }
                }
                else if (body.Length == 5 && body[2] == ':')
                {
                    if (!TryReadDigits(body, 0, 2, out offsetHours)
                        || !TryReadDigits(body, 3, 2, out offsetMinutes))
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }

                if (offsetHours > 14 || offsetMinutes > 59 || (offsetHours == 14 && offsetMinutes != 0))
                {
                    return false;
                }

                offset = new TimeSpan(offsetHours, offsetMinutes, 0);

                if (sign == '-')
                {
                    offset = -offset;
                }
            }

            try
            {
                value = new DateTimeOffset(year, month, day, hour, minute, second, offset);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        private static bool TryReadDigits(string text, int start, int length, out int value)
            => int.TryParse(
                text.AsSpan(start, length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out value);
    }
}
