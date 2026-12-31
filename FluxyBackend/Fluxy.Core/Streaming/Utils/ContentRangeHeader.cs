using System.Globalization;

namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// Validates and formats the single-range <c>Content-Range</c> header on upstream responses.
    /// </summary>
    public static class ContentRangeHeader
    {
        /// <summary>
        /// Parses a partial range header <c>bytes start-end/total</c>, requiring
        /// <c>start &lt;= end &lt; total</c>.
        /// </summary>
        public static bool TryParsePartial(
            string? value,
            out long start,
            out long end,
            out long total)
        {
            start = 0;
            end = 0;
            total = 0;

            if (!TrySplit(value, out var spec, out var totalText)
                || !TryParseNonNegative(totalText, out total)
                || total <= 0
                || spec == "*")
            {
                return false;
            }

            var dash = spec.IndexOf('-');

            if (dash <= 0 || spec.IndexOf('-', dash + 1) >= 0)
            {
                return false;
            }

            var startText = spec[..dash].Trim();
            var endText = spec[(dash + 1)..].Trim();

            if (!TryParseNonNegative(startText, out start)
                || !TryParseNonNegative(endText, out end)
                || start > end
                || end >= total)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Parses an unsatisfied range header <c>bytes */total</c>.
        /// </summary>
        public static bool TryParseUnsatisfied(string? value, out long total)
        {
            total = 0;

            return TrySplit(value, out var spec, out var totalText)
                && spec == "*"
                && TryParseNonNegative(totalText, out total);
        }

        /// <summary>The canonical partial range header spelling.</summary>
        public static string FormatPartial(long start, long end, long total)
            => $"bytes {start}-{end}/{total}";

        /// <summary>The canonical unsatisfied range header spelling.</summary>
        public static string FormatUnsatisfied(long total)
            => $"bytes */{total}";

        private static bool TrySplit(string? value, out string spec, out string totalText)
        {
            spec = string.Empty;
            totalText = string.Empty;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var text = value.Trim();

            if (!text.StartsWith("bytes", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (text.Length <= 5 || !char.IsWhiteSpace(text[5]))
            {
                return false;
            }

            var rest = text[5..].Trim();
            var slash = rest.IndexOf('/');

            if (slash <= 0 || rest.IndexOf('/', slash + 1) >= 0)
            {
                return false;
            }

            spec = rest[..slash].Trim();
            totalText = rest[(slash + 1)..].Trim();
            return spec.Length > 0 && totalText.Length > 0;
        }

        private static bool TryParseNonNegative(string text, out long value)
            => long.TryParse(
                text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out value)
                && value >= 0;
    }
}
