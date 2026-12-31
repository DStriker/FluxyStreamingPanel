using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The answer of resolving a <see cref="ByteRange"/> against a source length.
    /// </summary>
    public sealed record ByteRangeResult
    {
        /// <summary>Whether the range is satisfiable.</summary>
        public required ByteRangeStatus Status { get; init; }

        /// <summary>First byte of the slice when satisfiable; zero otherwise.</summary>
        public long Start { get; init; }

        /// <summary>Last byte of the slice when satisfiable; zero otherwise.</summary>
        public long End { get; init; }

        /// <summary>Number of bytes in the slice when satisfiable; zero otherwise.</summary>
        public long Length { get; init; }

        /// <summary>Complete length of the source the range was resolved against.</summary>
        public required long TotalLength { get; init; }

        /// <summary>The canonical <c>Content-Range</c> header value for this result.</summary>
        public string ContentRange => Status is ByteRangeStatus.Satisfiable
            ? $"bytes {Start}-{End}/{TotalLength}"
            : $"bytes */{TotalLength}";

        /// <summary>A satisfiable inclusive slice.</summary>
        public static ByteRangeResult Slice(long start, long end, long totalLength)
            => new()
            {
                Status = ByteRangeStatus.Satisfiable,
                Start = start,
                End = end,
                Length = end - start + 1,
                TotalLength = totalLength
            };

        /// <summary>An unsatisfiable range against a known total length.</summary>
        public static ByteRangeResult Unsatisfied(long totalLength)
            => new()
            {
                Status = ByteRangeStatus.Unsatisfiable,
                TotalLength = totalLength
            };
    }
}
