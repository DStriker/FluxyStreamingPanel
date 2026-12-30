using System.Text;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Text normalization and escaping shared by the playlist document builder and renderer.
    /// </summary>
    /// <remarks>
    /// Names, groups and logos are trimmed and runs of carriage-return/line-feed are collapsed to
    /// a single space before a format escapes them, so a stored value cannot inject a new record
    /// line into any format. Format-specific escaping stays in the renderer: M3U attribute values
    /// replace double quotes with apostrophes, XML values are sanitized of characters XML 1.0
    /// forbids and entity-escaped, and JSON is escaped by <c>JsonSerializer</c>.
    /// </remarks>
    public static class PlaylistText
    {
        /// <summary>Trims a display value and collapses CR/LF runs to one space.</summary>
        /// <param name="value">Raw stored value, or null.</param>
        public static string Normalize(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();

            if (trimmed.Length == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder(trimmed.Length);
            var lastWasNewline = false;

            foreach (var character in trimmed)
            {
                if (character is '\r' or '\n')
                {
                    if (!lastWasNewline)
                    {
                        builder.Append(' ');
                        lastWasNewline = true;
                    }

                    continue;
                }

                builder.Append(character);
                lastWasNewline = false;
            }

            return builder.ToString().Trim();
        }

        /// <summary>Normalizes a value and returns null when nothing remains.</summary>
        /// <param name="value">Raw stored value, or null.</param>
        public static string? NormalizeOrNull(string? value)
        {
            var normalized = Normalize(value);

            return normalized.Length == 0 ? null : normalized;
        }

        /// <summary>Escapes a normalized value for an M3U quoted attribute.</summary>
        /// <param name="value">Normalized value.</param>
        public static string EscapeM3uAttribute(string? value)
            => (value ?? string.Empty).Replace('"', '\'').Replace("\r", string.Empty).Replace("\n", string.Empty);

        /// <summary>
        /// Sanitizes characters XML 1.0 forbids and entity-escapes a value for a double-quoted XML
        /// attribute.
        /// </summary>
        /// <param name="value">Normalized value.</param>
        public static string EscapeXmlAttribute(string? value)
        {
            var safe = SanitizeXml(value);

            if (safe.Length == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder(safe.Length);

            foreach (var character in safe)
            {
                switch (character)
                {
                    case '&':
                        builder.Append("&amp;");
                        break;
                    case '<':
                        builder.Append("&lt;");
                        break;
                    case '>':
                        builder.Append("&gt;");
                        break;
                    case '"':
                        builder.Append("&quot;");
                        break;
                    case '\'':
                        builder.Append("&apos;");
                        break;
                    default:
                        builder.Append(character);
                        break;
                }
            }

            return builder.ToString();
        }

        private static string SanitizeXml(string? value)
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
    }
}
