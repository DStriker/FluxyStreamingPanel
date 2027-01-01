using Fluxy.Core.Portal.Utils;

namespace Fluxy.UnitTests.Portal
{
    /// <summary>Token minting, hashing, constant-time compare and device identity helpers.</summary>
    public sealed class PortalTokensTests
    {
        [Fact]
        public void TokenIsAlways64LowerCaseHexAndRandomIs32()
        {
            var first = PortalTokens.GenerateToken();
            var second = PortalTokens.GenerateToken();
            var random = PortalTokens.GenerateRandom();

            Assert.Equal(64, first.Length);
            Assert.Equal(64, second.Length);
            Assert.Equal(32, random.Length);
            Assert.NotEqual(first, second);
            Assert.Matches("^[0-9a-f]{64}$", first);
            Assert.Matches("^[0-9a-f]{32}$", random);
            Assert.True(PortalTokens.IsWellFormedToken(first));
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("short", false)]
        [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz", false)]
        public void MalformedTokensAreRejected(string? token, bool expected)
        {
            Assert.Equal(expected, PortalTokens.IsWellFormedToken(token));
        }

        [Fact]
        public void HashIs64LowerCaseHexAndMatchesConstantTimeEquality()
        {
            var token = PortalTokens.GenerateToken();
            var hash = PortalTokens.Hash(token);

            Assert.Equal(64, hash.Length);
            Assert.Matches("^[0-9a-f]{64}$", hash);
            Assert.True(PortalTokens.HashEquals(hash, hash));
            Assert.True(PortalTokens.HashEquals(hash, PortalTokens.Hash(token)));
            Assert.False(PortalTokens.HashEquals(hash, PortalTokens.Hash(token + "x")));
            Assert.False(PortalTokens.HashEquals(null, hash));
            Assert.False(PortalTokens.HashEquals(hash, null));
            Assert.False(PortalTokens.HashEquals("abc", hash));
        }

        [Fact]
        public void DeviceIdentityTrimsDeviceIdThenFallsBackToSerial()
        {
            Assert.Equal("ABC123", PortalTokens.NormalizeDeviceIdentity("  ABC123 ", "SERIAL"));
            Assert.Equal("SERIAL", PortalTokens.NormalizeDeviceIdentity("   ", "  SERIAL "));
            Assert.Null(PortalTokens.NormalizeDeviceIdentity(null, " "));
            Assert.Equal(
                PortalTokens.Hash("ABC123"),
                PortalTokens.HashDeviceIdentity("  ABC123 "));
            Assert.Null(PortalTokens.HashDeviceIdentity(" "));
        }
    }
}
