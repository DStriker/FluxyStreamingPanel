using Fluxy.Application.PlayerApi.Utils;
using Fluxy.Core.Streams.Enums;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// The frozen lower-case wire names of <see cref="VideoStreamType"/> and which kinds the
    /// HLS-first player may play when the subscription's effective formats allow HLS.
    /// </summary>
    public sealed class PlayerApiStreamTypesTests
    {
        [Theory]
        [InlineData(VideoStreamType.Permanent, "permanent")]
        [InlineData(VideoStreamType.OnDemand, "ondemand")]
        [InlineData(VideoStreamType.Redirect, "redirect")]
        [InlineData(VideoStreamType.OnlineSeries, "onlineseries")]
        [InlineData(VideoStreamType.VodPlaylist, "vodplaylist")]
        [InlineData(VideoStreamType.FilePlaylist, "fileplaylist")]
        public void WireNameMapsEveryStreamTypeToItsFrozenLowerCaseName(
            VideoStreamType type,
            string expected)
        {
            Assert.Equal(expected, PlayerApiStreamTypes.WireName(type));
        }

        [Fact]
        public void WireNameRejectsAnUnknownStreamType()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => PlayerApiStreamTypes.WireName((VideoStreamType)99));
        }

        [Theory]
        [InlineData(VideoStreamType.Permanent, true)]
        [InlineData(VideoStreamType.OnlineSeries, true)]
        [InlineData(VideoStreamType.VodPlaylist, true)]
        [InlineData(VideoStreamType.FilePlaylist, true)]
        [InlineData(VideoStreamType.OnDemand, false)]
        [InlineData(VideoStreamType.Redirect, false)]
        public void IsHlsCapableTypeTrueOnlyForTheGeneratedKinds(
            VideoStreamType type,
            bool expected)
        {
            Assert.Equal(expected, PlayerApiStreamTypes.IsHlsCapableType(type));
        }

        [Fact]
        public void IsHlsCapableTypeTreatsAnUnknownStreamTypeAsNotGenerated()
        {
            Assert.False(PlayerApiStreamTypes.IsHlsCapableType((VideoStreamType)99));
        }
    }
}
