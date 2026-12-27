using Fluxy.Application.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The shared magic-byte classifier: gzip, the three zip signatures, plain fallback and
    /// short or trailing prefixes.
    /// </summary>
    public sealed class EpgSourcePayloadClassifierTests
    {
        public static TheoryData<byte[], EpgSourcePayloadFormat> PrefixCases => new()
        {
            { [0x1F, 0x8B], EpgSourcePayloadFormat.GZip },
            { [0x1F, 0x8B, 0x08, 0x00], EpgSourcePayloadFormat.GZip },
            { [0x50, 0x4B, 0x03, 0x04], EpgSourcePayloadFormat.Zip },
            { [0x50, 0x4B, 0x05, 0x06], EpgSourcePayloadFormat.Zip },
            { [0x50, 0x4B, 0x07, 0x08], EpgSourcePayloadFormat.Zip },
            { [0x50, 0x4B, 0x01, 0x02], EpgSourcePayloadFormat.PlainXml },
            { [0x50, 0x4B], EpgSourcePayloadFormat.PlainXml },
            { [0x50], EpgSourcePayloadFormat.PlainXml },
            { [0x1F], EpgSourcePayloadFormat.PlainXml },
            { [0x3C, 0x74, 0x76, 0x3E], EpgSourcePayloadFormat.PlainXml }
        };

        [Theory]
        [MemberData(nameof(PrefixCases))]
        public void MagicBytesSelectTheFormat(byte[] prefix, EpgSourcePayloadFormat expected)
        {
            Assert.Equal(expected, EpgSourcePayloadClassifier.Classify(prefix));
        }

        [Fact]
        public void AnEmptyPrefixIsPlainAndLongerInputsUseTheLeadingBytes()
        {
            Assert.Equal(4, EpgSourcePayloadClassifier.PrefixLength);
            Assert.Equal(
                EpgSourcePayloadFormat.PlainXml,
                EpgSourcePayloadClassifier.Classify(ReadOnlySpan<byte>.Empty));
            Assert.Equal(
                EpgSourcePayloadFormat.GZip,
                EpgSourcePayloadClassifier.Classify([0x1F, 0x8B, 0x08, 0x00, 0xAA, 0xBB]));
            Assert.Equal(
                EpgSourcePayloadFormat.Zip,
                EpgSourcePayloadClassifier.Classify([0x50, 0x4B, 0x03, 0x04, 0x99]));
        }
    }
}
