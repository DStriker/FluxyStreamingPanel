using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// Stream-type parsing, name round trips and D22 effective-type rules.
    /// </summary>
    public sealed class RelayStreamTypesTests
    {
        [Theory]
        [InlineData(null, RelayStreamType.MpegTs)]
        [InlineData("", RelayStreamType.MpegTs)]
        [InlineData("ts", RelayStreamType.MpegTs)]
        [InlineData("TS", RelayStreamType.MpegTs)]
        [InlineData("hls", RelayStreamType.Hls)]
        [InlineData(" HLS ", RelayStreamType.Hls)]
        public void OptionalTypeDefaultsToTsAndAcceptsBothNames(
            string? value,
            RelayStreamType expected)
        {
            Assert.True(RelayStreamTypes.TryParse(value, out var parsed));
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData("mpegts")]
        [InlineData("mp4")]
        [InlineData("hls2")]
        public void UnknownStreamTypeIsRejected(string value)
        {
            Assert.False(RelayStreamTypes.TryParse(value, out _));
        }

        [Fact]
        public void TypeNamesRoundTripAndFormatsGate()
        {
            Assert.Equal("ts", RelayStreamTypes.NameOf(RelayStreamType.MpegTs));
            Assert.Equal("hls", RelayStreamTypes.NameOf(RelayStreamType.Hls));

            Assert.True(RelayStreamTypes.Allows(SubscriptionOutputFormat.MpegTs, RelayStreamType.MpegTs));
            Assert.False(RelayStreamTypes.Allows(SubscriptionOutputFormat.MpegTs, RelayStreamType.Hls));
            Assert.True(RelayStreamTypes.Allows(
                SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                RelayStreamType.Hls));
        }

        [Fact]
        public void RedirectEffectiveTypeDependsOnFirstSourcePath()
        {
            Assert.Equal(
                RelayStreamType.Hls,
                RelayStreamTypes.RedirectEffectiveType(["https://cdn.example/live/channel.m3u8"]));

            Assert.Equal(
                RelayStreamType.MpegTs,
                RelayStreamTypes.RedirectEffectiveType(["https://cdn.example/live/channel.ts"]));

            Assert.Equal(
                RelayStreamType.MpegTs,
                RelayStreamTypes.RedirectEffectiveType([]));
        }
    }
}
