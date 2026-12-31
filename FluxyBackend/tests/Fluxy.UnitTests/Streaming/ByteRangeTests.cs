using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Utils;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// Single-range parsing, resolution and upstream Content-Range validation.
    /// </summary>
    public sealed class ByteRangeTests
    {
        [Theory]
        [InlineData("bytes=0-99", 0L, 99L, null)]
        [InlineData("bytes=100-", 100L, null, null)]
        [InlineData("bytes=-50", null, null, 50L)]
        [InlineData(" BYTES=5-9", 5L, 9L, null)]
        [InlineData("bytes=5-9", 5L, 9L, null)]
        public void ValidSingleRangesParse(
            string header,
            long? start,
            long? end,
            long? suffix)
        {
            Assert.True(ByteRange.TryParse(header, out var range));
            Assert.NotNull(range);
            Assert.Equal(start, range!.Start);
            Assert.Equal(end, range.End);
            Assert.Equal(suffix, range.SuffixLength);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("bytes=0-1,3-4")]
        [InlineData("items=0-1")]
        [InlineData("bytes=5-2")]
        [InlineData("bytes=abc")]
        [InlineData("bytes=-")]
        [InlineData("bytes=1-2-3")]
        public void MalformedOrMultipleRangesAreIgnored(string? header)
        {
            Assert.False(ByteRange.TryParse(header, out var range));
            Assert.Null(range);
        }

        [Fact]
        public void ResolveClampsAndReportsUnsatisfiable()
        {
            Assert.True(ByteRange.TryParse("bytes=10-999", out var range));
            var resolved = range!.Resolve(100);
            Assert.Equal(ByteRangeStatus.Satisfiable, resolved.Status);
            Assert.Equal(10, resolved.Start);
            Assert.Equal(99, resolved.End);
            Assert.Equal(90, resolved.Length);
            Assert.Equal("bytes 10-99/100", resolved.ContentRange);

            Assert.True(ByteRange.TryParse("bytes=-500", out var suffix));
            var suffixResult = suffix!.Resolve(100);
            Assert.Equal(0, suffixResult.Start);
            Assert.Equal(99, suffixResult.End);
            Assert.Equal(100, suffixResult.Length);

            Assert.True(ByteRange.TryParse("bytes=100-199", out var beyond));
            var unsatisfied = beyond!.Resolve(100);
            Assert.Equal(ByteRangeStatus.Unsatisfiable, unsatisfied.Status);
            Assert.Equal("bytes */100", unsatisfied.ContentRange);

            Assert.True(ByteRange.TryParse("bytes=50-", out var open));
            Assert.Equal(50, open!.Resolve(100).Length);
            Assert.Equal("bytes=50-", open.ToHeaderValue());

            Assert.True(ByteRange.TryParse("bytes=-5", out var suffixZero));
            Assert.Equal("bytes=-5", suffixZero!.ToHeaderValue());
        }

        [Fact]
        public void ZeroLengthSourceRejectsEveryRange()
        {
            Assert.True(ByteRange.TryParse("bytes=0-0", out var range));
            Assert.Equal(ByteRangeStatus.Unsatisfiable, range!.Resolve(0).Status);
        }

        [Theory]
        [InlineData("bytes 0-9/10", 0L, 9L, 10L)]
        [InlineData("bytes 5-9/10", 5L, 9L, 10L)]
        public void PartialContentRangeParses(string header, long start, long end, long total)
        {
            Assert.True(ContentRangeHeader.TryParsePartial(header, out var parsedStart, out var parsedEnd, out var parsedTotal));
            Assert.Equal(start, parsedStart);
            Assert.Equal(end, parsedEnd);
            Assert.Equal(total, parsedTotal);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("bytes */10")]
        [InlineData("bytes 9-5/10")]
        [InlineData("bytes 0-10/10")]
        [InlineData("bytes 0-9/*")]
        [InlineData("items 0-9/10")]
        public void InvalidPartialContentRangeFails(string? header)
        {
            Assert.False(ContentRangeHeader.TryParsePartial(header, out _, out _, out _));
        }

        [Fact]
        public void UnsatisfiedContentRangeParses()
        {
            Assert.True(ContentRangeHeader.TryParseUnsatisfied("bytes */100", out var total));
            Assert.Equal(100, total);
            Assert.False(ContentRangeHeader.TryParseUnsatisfied("bytes 0-1/100", out _));
            Assert.Equal("bytes */100", ContentRangeHeader.FormatUnsatisfied(total));
        }
    }
}
