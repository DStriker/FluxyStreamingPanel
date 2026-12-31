using Fluxy.Core.Archive.Utils;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Strict timeshift path parsing: decimal duration bounds and offset-aware ISO-8601 dates.
    /// </summary>
    public sealed class TimeshiftParsingTests
    {
        [Theory]
        [InlineData("1", 1)]
        [InlineData("10080", 10080)]
        [InlineData("00060", 60)]
        public void DurationAcceptsStrictDigitsWithinRange(string raw, int expected)
        {
            Assert.True(TimeshiftLimits.TryParseDurationMinutes(raw, out var minutes));
            Assert.Equal(expected, minutes);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("+5")]
        [InlineData(" 5")]
        [InlineData("5 ")]
        [InlineData("10081")]
        [InlineData("1.5")]
        [InlineData("1a")]
        public void DurationRefusesSignsWhitespaceNonDigitsAndOutOfRange(string? raw)
        {
            Assert.False(TimeshiftLimits.TryParseDurationMinutes(raw, out _));
        }

        [Theory]
        [InlineData("2026-01-02T03:04:05Z", "2026-01-02T03:04:05Z")]
        [InlineData("2026-01-02T03:04:05.1Z", "2026-01-02T03:04:05.1000000Z")]
        [InlineData("2026-01-02T03:04:05.1234567Z", "2026-01-02T03:04:05.1234567Z")]
        [InlineData("2026-01-02T05:04:05+02:00", "2026-01-02T03:04:05Z")]
        [InlineData("2026-01-02T03:04:05-05:30", "2026-01-02T08:34:05Z")]
        public void DateParsesOffsetsFractionsAndNormalizesUtc(string raw, string expectedUtc)
        {
            Assert.True(TimeshiftDateParser.TryParse(raw, out var parsed));
            Assert.Equal(
                DateTimeOffset.Parse(expectedUtc, System.Globalization.CultureInfo.InvariantCulture),
                parsed);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("2026-01-02")]
        [InlineData("2026-01-02T03:04:05")]
        [InlineData("2026-01-02 03:04:05Z")]
        [InlineData("2026-01-02T03:04:05Zx")]
        [InlineData(" 2026-01-02T03:04:05Z")]
        [InlineData("2026-02-30T03:04:05Z")]
        [InlineData("2026-01-02T24:00:00Z")]
        [InlineData("2026-01-02T03:04:05+14:30")]
        [InlineData("2026-01-02T03:04:05+99:00")]
        [InlineData("2026-01-02T03:04:05+0200")]
        [InlineData("2026-01-02T03:04:05.12345678Z")]
        public void DateRefusesDateOnlyMissingOffsetSpacesExtraAndInvalidValues(string? raw)
        {
            Assert.False(TimeshiftDateParser.TryParse(raw, out _));
        }
    }
}
