using Fluxy.Application.PublicAccess.Utils;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// The public request authority helper: request Host/Scheme are the truth, forwarded headers
    /// are trusted only from a configured trusted proxy, invalid forwarded values fall back and
    /// an absent host falls back to the documented main-server defaults.
    /// </summary>
    public sealed class PublicApiRequestAuthorityTests
    {
        private static readonly string[] Trusted = ["203.0.113.10", "10.0.0.0/8"];

        [Fact]
        public void RequestHostAndSchemeAreUsedWithoutTrustedProxy()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "198.51.100.7",
                host: "media.example:8443",
                scheme: "https",
                forwardedHost: "spoofed.example",
                forwardedProto: "http",
                trustedProxies: Trusted);

            Assert.Equal("https://media.example:8443", baseUrl);
        }

        [Fact]
        public void TrustedProxyForwardedHostAndProtoAreUsed()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "203.0.113.10",
                host: "internal.example:5159",
                scheme: "http",
                forwardedHost: "media.example:8443, second.example",
                forwardedProto: "https, http",
                trustedProxies: Trusted);

            Assert.Equal("https://media.example:8443", baseUrl);
        }

        [Fact]
        public void TrustedProxyInCidrRangeCountsAsTrusted()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "10.20.30.40",
                host: "internal.example:5159",
                scheme: "http",
                forwardedHost: "media.example",
                forwardedProto: "https",
                trustedProxies: Trusted);

            Assert.Equal("https://media.example", baseUrl);
        }

        [Theory]
        [InlineData("")]
        [InlineData("http://evil.example/path")]
        [InlineData("media.example/path")]
        [InlineData("media.example\r\nX: y")]
        public void InvalidForwardedHostFallsBackToRequestHost(string forwardedHost)
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "203.0.113.10",
                host: "request.example:8443",
                scheme: "https",
                forwardedHost: forwardedHost,
                forwardedProto: null,
                trustedProxies: Trusted);

            Assert.Equal("https://request.example:8443", baseUrl);
        }

        [Fact]
        public void InvalidForwardedProtoFallsBackToRequestScheme()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "203.0.113.10",
                host: "request.example:8443",
                scheme: "https",
                forwardedHost: "media.example:8443",
                forwardedProto: "ftp",
                trustedProxies: Trusted);

            Assert.Equal("https://media.example:8443", baseUrl);
        }

        [Fact]
        public void AbsentHostFallsBackToMainServerDefaults()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "198.51.100.7",
                host: null,
                scheme: "https",
                forwardedHost: null,
                forwardedProto: null,
                trustedProxies: Trusted);

            Assert.Equal("https://127.0.0.1:5159", baseUrl);
        }

        [Fact]
        public void AbsentSchemeFallsBackToHttp()
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: null,
                host: "media.example",
                scheme: null,
                forwardedHost: null,
                forwardedProto: null,
                trustedProxies: null);

            Assert.Equal("http://media.example", baseUrl);
        }

        [Theory]
        [InlineData("[::1]:8443")]
        [InlineData("media.example:8443")]
        [InlineData("10.0.0.1")]
        public void ValidHostShapesArePreserved(string host)
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                remoteAddress: "198.51.100.7",
                host: host,
                scheme: "http",
                forwardedHost: null,
                forwardedProto: null,
                trustedProxies: Trusted);

            Assert.Equal("http://" + host, baseUrl);
        }
    }
}
