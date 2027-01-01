using System.Globalization;
using System.Text;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Builds the safe attachment filename for a rendered playlist, including the installation's
    /// configured service name, and the matching RFC 5987 header pair.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The filename pattern is <c>{serviceSegment}-{playlistId}-{slug}-{streamType}{extension}</c>.
    /// The service segment comes from <c>ApplicationSettingsSnapshot.ServiceName</c>, normalized
    /// to Unicode letters/digits (combining marks preserved) with every other character run
    /// collapsed to a single hyphen; it is trimmed and truncated to at most
    /// <see cref="ServiceSegmentMaxLength"/> characters and
    /// <see cref="ServiceSegmentMaxUtf8Bytes"/> UTF-8 bytes. A blank, punctuation-only or
    /// unrepresentable name falls back to <see cref="FallbackServiceSegment"/> (<c>fluxy</c>).
    /// The playlist identifier, canonical slug, stream type and catalog extension are untouched.
    /// </para>
    /// <para>
    /// The display filename keeps configured non-ASCII names (for example Cyrillic) and is carried
    /// in <c>filename*=UTF-8''...</c>, while the quoted <c>filename="..."</c> fallback carries
    /// only ASCII letters/digits and hyphens for the service segment (falling back to
    /// <c>fluxy</c> when the name has no ASCII letters/digits). Both values are safe for the
    /// <c>Content-Disposition</c> header: no quotes, backslashes, path separators, CR/LF or
    /// control characters can survive sanitization, and the RFC 5987 value percent-encodes every
    /// non-attr-char byte.
    /// </para>
    /// <para>
    /// The service name affects only the response filename; it does not enter the playlist body
    /// or its fingerprint, so the rendered cache entry is unaffected by a service-name change.
    /// </para>
    /// </remarks>
    public static class PlaylistFileName
    {
        /// <summary>Service segment used when the configured name is blank or unsafe.</summary>
        public const string FallbackServiceSegment = "fluxy";

        /// <summary>Longest service name segment, in Unicode scalars.</summary>
        public const int ServiceSegmentMaxLength = 60;

        /// <summary>Longest service name segment, in UTF-8 bytes.</summary>
        public const int ServiceSegmentMaxUtf8Bytes = 120;

        /// <summary>Builds the display filename and its ASCII fallback filename.</summary>
        /// <param name="serviceName">Configured installation service name, or null.</param>
        /// <param name="playlistId">Playlist identifier.</param>
        /// <param name="slug">Canonical lower-case playlist format slug.</param>
        /// <param name="streamType">Canonical stream type (<c>ts</c> / <c>hls</c>).</param>
        /// <param name="extension">Catalog extension including the leading dot.</param>
        public static (string Display, string Ascii) Build(
            string? serviceName,
            string playlistId,
            string slug,
            string streamType,
            string extension)
        {
            var suffix = $"{playlistId}-{slug}-{streamType}{extension}";

            return (
                $"{ServiceSegment(serviceName, asciiOnly: false)}-{suffix}",
                $"{ServiceSegment(serviceName, asciiOnly: true)}-{suffix}");
        }

        /// <summary>
        /// Builds the <c>Content-Disposition</c> value carrying the ASCII fallback in
        /// <c>filename</c> and the display filename in RFC 5987 <c>filename*</c>.
        /// </summary>
        /// <param name="fileName">Display filename from <see cref="Build"/>.</param>
        /// <param name="asciiFileName">ASCII fallback filename from <see cref="Build"/>.</param>
        public static string ContentDisposition(string fileName, string asciiFileName)
            => $"attachment; filename=\"{asciiFileName}\"; filename*=UTF-8''{EncodeRfc5987(fileName)}";

        /// <summary>
        /// Percent-encodes a filename for RFC 5987 <c>filename*=UTF-8''...</c>: ASCII attr-chars
        /// stay literal, every other UTF-8 byte is an upper-case <c>%XX</c> escape.
        /// </summary>
        /// <param name="value">Filename value to encode.</param>
        public static string EncodeRfc5987(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var builder = new StringBuilder(bytes.Length * 3);

            foreach (var valueByte in bytes)
            {
                if (IsAttrChar(valueByte))
                {
                    builder.Append((char)valueByte);
                }
                else
                {
                    builder.Append('%').Append(valueByte.ToString("X2", CultureInfo.InvariantCulture));
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Normalizes the service name into one filename segment, in its display (Unicode) or
        /// ASCII fallback form.
        /// </summary>
        /// <param name="serviceName">Raw configured service name, or null.</param>
        /// <param name="asciiOnly">True for the ASCII fallback segment.</param>
        public static string ServiceSegment(string? serviceName, bool asciiOnly)
        {
            if (string.IsNullOrEmpty(serviceName))
            {
                return FallbackServiceSegment;
            }

            var builder = new StringBuilder();
            var scalarCount = 0;
            var utf8Bytes = 0;
            var separatorPending = false;

            foreach (var rune in serviceName.EnumerateRunes())
            {
                var keep = asciiOnly
                    ? IsAsciiLetterOrDigit(rune)
                    : Rune.IsLetterOrDigit(rune) || IsCombiningMark(rune);

                if (!keep)
                {
                    if (builder.Length > 0)
                    {
                        separatorPending = true;
                    }

                    continue;
                }

                if (scalarCount >= ServiceSegmentMaxLength
                    || utf8Bytes + rune.Utf8SequenceLength > ServiceSegmentMaxUtf8Bytes)
                {
                    break;
                }

                if (separatorPending && builder.Length > 0)
                {
                    if (scalarCount + 1 >= ServiceSegmentMaxLength
                        || utf8Bytes + 1 > ServiceSegmentMaxUtf8Bytes)
                    {
                        break;
                    }

                    builder.Append('-');
                    scalarCount++;
                    utf8Bytes++;
                }

                separatorPending = false;
                builder.Append(rune.ToString());
                scalarCount++;
                utf8Bytes += rune.Utf8SequenceLength;
            }

            var segment = builder.ToString().Trim('-');

            return segment.Length == 0 ? FallbackServiceSegment : segment;
        }

        private static bool IsAsciiLetterOrDigit(Rune rune)
            => rune.IsAscii && (Rune.IsLetterOrDigit(rune));

        private static bool IsCombiningMark(Rune rune)
            => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;

        private static bool IsAttrChar(byte value)
            => (value >= 'A' && value <= 'Z')
                || (value >= 'a' && value <= 'z')
                || (value >= '0' && value <= '9')
                || value is (byte)'!' or (byte)'#' or (byte)'$' or (byte)'&' or (byte)'+'
                    or (byte)'-' or (byte)'.' or (byte)'^' or (byte)'_' or (byte)'`'
                    or (byte)'|' or (byte)'~';
    }
}
