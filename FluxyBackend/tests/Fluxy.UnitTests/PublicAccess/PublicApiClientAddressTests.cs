using Fluxy.Application.PublicAccess.Utils;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// Trusted-proxy client address resolution: socket address by default, X-Forwarded-For only
    /// from a trusted immediate peer (exact or CIDR), and the left-most valid literal when
    /// trusted.
    /// </summary>
    public sealed class PublicApiClientAddressTests
    {
        [Fact]
        public void SocketAddressIsUsedWhenNoForwardedHeaderIsPresent()
        {
            Assert.Equal(
                "203.0.113.5",
                PublicApiClientAddress.Resolve("203.0.113.5", null, ["203.0.113.0/24"]));
        }

        [Fact]
        public void UntrustedPeerIgnoresForwardedFor()
        {
            Assert.Equal(
                "203.0.113.5",
                PublicApiClientAddress.Resolve(
                    "203.0.113.5",
                    "198.51.100.7",
                    ["10.0.0.0/8"]));
        }

        [Fact]
        public void NoTrustedProxyListIgnoresForwardedFor()
        {
            Assert.Equal(
                "203.0.113.5",
                PublicApiClientAddress.Resolve("203.0.113.5", "198.51.100.7", []));
        }

        [Theory]
        [InlineData("10.0.0.7", "198.51.100.7, 10.0.0.7", "198.51.100.7")]
        [InlineData("10.0.0.7", "198.51.100.7, 10.0.0.9", "198.51.100.7")]
        [InlineData("2001:db8::1", "2001:db8::2, 2001:db8::1", "2001:db8::2")]
        public void TrustedPeerWalksForwardedChainRightToLeftSkippingTrustedProxies(
            string remote,
            string header,
            string expected)
        {
            var trusted = remote.StartsWith("2001:", StringComparison.Ordinal)
                ? new[] { "2001:db8::1" }
                : new[] { "10.0.0.0/8" };

            Assert.Equal(
                expected,
                PublicApiClientAddress.Resolve(remote, header, trusted));
        }

        [Fact]
        public void RightToLeftWalkIgnoresASpoofedLeftMostForwardedAddress()
        {
            // A client prepends 192.0.2.1; the trusted proxy appends the real peer 203.0.113.5.
            Assert.Equal(
                "203.0.113.5",
                PublicApiClientAddress.Resolve(
                    "10.0.0.7",
                    "192.0.2.1, 203.0.113.5, 10.0.0.7",
                    ["10.0.0.0/8"]));
        }

        [Fact]
        public void EveryTrustedOrInvalidForwardedEntryFallsBackToTheImmediatePeer()
        {
            Assert.Equal(
                "10.0.0.7",
                PublicApiClientAddress.Resolve(
                    "10.0.0.7",
                    "10.0.0.9, not-an-ip, 10.0.0.8",
                    ["10.0.0.0/8"]));
        }

        [Fact]
        public void InvalidForwardedValueFallsBackToSocketAddress()
        {
            Assert.Equal(
                "10.0.0.7",
                PublicApiClientAddress.Resolve("10.0.0.7", "not-an-ip", ["10.0.0.0/8"]));
        }

        [Fact]
        public void MissingRemoteAddressFallsBackToUnknownPlaceholder()
        {
            Assert.Equal("unknown", PublicApiClientAddress.Resolve(null, null, []));
        }
    }
}
