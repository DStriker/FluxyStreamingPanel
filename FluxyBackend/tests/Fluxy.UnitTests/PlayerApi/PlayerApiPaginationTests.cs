using Fluxy.Application.PlayerApi.Utils;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// Tolerant page/limit normalization of the Player API: defaults, below-one fallbacks,
    /// ceiling clamping and unparsable input.
    /// </summary>
    public sealed class PlayerApiPaginationTests
    {
        [Theory]
        [InlineData(null, null, 1, 50)]
        [InlineData("", "", 1, 50)]
        [InlineData("abc", "xyz", 1, 50)]
        [InlineData("0", "0", 1, 50)]
        [InlineData("-5", "-5", 1, 50)]
        [InlineData("1", "1", 1, 1)]
        [InlineData("3", "200", 3, 200)]
        [InlineData("0", "999", 1, 200)]
        [InlineData("2.5", "10", 1, 10)]
        public void ParsesDefaultsClampsAndTolerantValues(
            string? page,
            string? limit,
            int expectedPage,
            int expectedLimit)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            Assert.Equal(expectedPage, normalizedPage);
            Assert.Equal(expectedLimit, normalizedLimit);
        }

        [Fact]
        public void OverflowingValuesClampInsteadOfFallingBack()
        {
            var (page, limit) = PlayerApiPagination.Parse(" 7 ", "99999999999999999999");

            Assert.Equal(7, page);
            Assert.Equal(200, limit);
        }
    }
}
