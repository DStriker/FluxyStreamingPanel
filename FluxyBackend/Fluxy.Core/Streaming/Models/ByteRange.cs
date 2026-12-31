using System.Globalization;
using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// One syntactically valid single byte range parsed from a client's <c>Range</c> header.
    /// </summary>
    /// <remarks>
    /// The parser accepts exactly the three single-range forms <c>bytes=start-end</c>,
    /// <c>bytes=start-</c> and <c>bytes=-suffix</c>. Multiple ranges, malformed syntax, reversed
    /// bounds and a missing header are all answered false and therefore ignored as a full 200
    /// response - they are not a refusal.
    /// </remarks>
    public sealed record ByteRange
    {
        private const string UnitPrefix = "bytes=";

        /// <summary>First byte position, or null for a suffix range.</summary>
        public long? Start { get; init; }

        /// <summary>Last byte position, or null for an open-ended or suffix range.</summary>
        public long? End { get; init; }

        /// <summary>Number of trailing bytes for <c>bytes=-suffix</c>, or null otherwise.</summary>
        public long? SuffixLength { get; init; }

        /// <summary>
        /// Parses a single-range header into its bounds. Returns false for a missing, malformed,
        /// multi-range or reversed value so the caller ignores it and serves the full source.
        /// </summary>
        /// <param name="header">Raw <c>Range</c> header value, possibly null.</param>
        /// <param name="range">Parsed range when the value is usable, else null.</param>
        public static bool TryParse(string? header, out ByteRange? range)
        {
            range = null;

            if (string.IsNullOrWhiteSpace(header))
            {
                return false;
            }

            var text = header.Trim();

            if (!text.StartsWith(UnitPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var spec = text[UnitPrefix.Length..].Trim();

            if (spec.Length == 0 || spec.Contains(','))
            {
                return false;
            }

            var dash = spec.IndexOf('-');

            if (dash < 0 || spec.IndexOf('-', dash + 1) >= 0)
            {
                return false;
            }

            var left = spec[..dash].Trim();
            var right = spec[(dash + 1)..].Trim();

            if (left.Length == 0 && right.Length == 0)
            {
                return false;
            }

            if (left.Length == 0)
            {
                if (!TryParseNonNegative(right, out var suffix))
                {
                    return false;
                }

                range = new ByteRange { SuffixLength = suffix };
                return true;
            }

            if (!TryParseNonNegative(left, out var start))
            {
                return false;
            }

            if (right.Length == 0)
            {
                range = new ByteRange { Start = start };
                return true;
            }

            if (!TryParseNonNegative(right, out var end) || end < start)
            {
                return false;
            }

            range = new ByteRange { Start = start, End = end };
            return true;
        }

        /// <summary>The canonical header spelling sent upstream for this range.</summary>
        public string ToHeaderValue()
        {
            if (SuffixLength is { } suffix)
            {
                return $"bytes=-{suffix}";
            }

            return End is { } end
                ? $"bytes={Start}-{end}"
                : $"bytes={Start}-";
        }

        /// <summary>
        /// Resolves this range against a source length into a satisfiable slice or an
        /// unsatisfiable answer.
        /// </summary>
        /// <param name="totalLength">Length of the source in bytes; negatives are treated as zero.</param>
        public ByteRangeResult Resolve(long totalLength)
        {
            if (totalLength < 0)
            {
                totalLength = 0;
            }

            if (SuffixLength is { } suffix)
            {
                if (suffix <= 0 || totalLength == 0)
                {
                    return ByteRangeResult.Unsatisfied(totalLength);
                }

                var start = suffix >= totalLength ? 0 : totalLength - suffix;

                return ByteRangeResult.Slice(start, totalLength - 1, totalLength);
            }

            if (Start is not { } first || totalLength == 0 || first >= totalLength)
            {
                return ByteRangeResult.Unsatisfied(totalLength);
            }

            var last = End ?? totalLength - 1;

            if (last >= totalLength)
            {
                last = totalLength - 1;
            }

            return ByteRangeResult.Slice(first, last, totalLength);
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
