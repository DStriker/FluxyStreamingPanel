using System.Net;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The SSRF and URL policy: public literals pass, local and special-purpose ranges are
    /// refused before a request is built, and URL syntax and userinfo are handled the way the
    /// fetcher depends on.
    /// </summary>
    public sealed class EpgSourceTargetPolicyTests
    {
        [Theory]
        [InlineData("http://93.184.216.34/guide.xml")]
        [InlineData("https://8.8.8.8/guide.xml")]
        [InlineData("http://[2001:4860:4860::8888]/guide.xml")]
        public async Task PublicLiteralsAreAllowedWithoutTouchingTheNetwork(string url)
        {
            var failure = await EpgSourceTargetPolicy.ValidateAsync(
                url,
                TestContext.Current.CancellationToken);

            Assert.Null(failure);
        }

        [Theory]
        [InlineData("http://127.0.0.1/guide.xml")]
        [InlineData("http://10.0.0.1/guide.xml")]
        [InlineData("http://172.16.0.1/guide.xml")]
        [InlineData("http://192.168.1.1/guide.xml")]
        [InlineData("http://169.254.169.254/latest/meta-data")]
        [InlineData("http://100.100.100.200/guide.xml")]
        [InlineData("http://0.0.0.0/guide.xml")]
        [InlineData("http://224.0.0.1/guide.xml")]
        [InlineData("http://255.255.255.255/guide.xml")]
        [InlineData("http://100.64.0.1/guide.xml")]
        [InlineData("http://[::1]/guide.xml")]
        [InlineData("http://[fe80::1]/guide.xml")]
        [InlineData("http://[fc00::1]/guide.xml")]
        [InlineData("http://[::]/guide.xml")]
        [InlineData("http://[ff02::1]/guide.xml")]
        [InlineData("http://[::ffff:127.0.0.1]/guide.xml")]
        [InlineData("http://[::ffff:10.0.0.1]/guide.xml")]
        public async Task BlockedLiteralsAreRefused(string url)
        {
            var failure = await EpgSourceTargetPolicy.ValidateAsync(
                url,
                TestContext.Current.CancellationToken);

            Assert.Equal(EpgRefreshFailure.BlockedTarget, failure);
        }

        [Fact]
        public async Task LocalhostIsBlockedAndAnUnresolvableHostIsItsOwnCategory()
        {
            Assert.Equal(
                EpgRefreshFailure.BlockedTarget,
                await EpgSourceTargetPolicy.ValidateAsync(
                    "http://localhost/guide.xml",
                    TestContext.Current.CancellationToken));

            Assert.Equal(
                EpgRefreshFailure.UnresolvableTarget,
                await EpgSourceTargetPolicy.ValidateAsync(
                    "http://no-such-epg-source-host.invalid/guide.xml",
                    TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("example.test/guide.xml")]
        [InlineData("/var/guides/guide.xml")]
        [InlineData("ftp://93.184.216.34/guide.xml")]
        [InlineData("file:///C:/guides/guide.xml")]
        public async Task NonHttpOrRelativeUrlsAreInvalid(string url)
        {
            var failure = await EpgSourceTargetPolicy.ValidateAsync(
                url,
                TestContext.Current.CancellationToken);

            Assert.Equal(EpgRefreshFailure.InvalidUrl, failure);
        }

        [Fact]
        public void UserInfoIsStrippedFromTheRequestUri()
        {
            var parsed = EpgSourceTargetPolicy.TryParseHttpUri(
                "http://user:secret@93.184.216.34:8080/guide.xml?x=1",
                out var uri);

            Assert.True(parsed);
            Assert.Equal("user:secret", uri.UserInfo);

            var stripped = EpgSourceTargetPolicy.StripUserInfo(uri);

            Assert.Equal("http://93.184.216.34:8080/guide.xml?x=1", stripped.ToString());
            Assert.Equal(string.Empty, stripped.UserInfo);
        }

        [Fact]
        public void AnAddressIsJudgedByItsIpv4FormWhenMapped()
        {
            Assert.True(EpgSourceTargetPolicy.IsBlocked(IPAddress.Parse("::ffff:127.0.0.1")));
            Assert.True(EpgSourceTargetPolicy.IsBlocked(IPAddress.Parse("::ffff:192.168.1.1")));
            Assert.False(EpgSourceTargetPolicy.IsBlocked(IPAddress.Parse("::ffff:8.8.8.8")));
            Assert.False(EpgSourceTargetPolicy.IsBlocked(IPAddress.Parse("93.184.216.34")));
            Assert.False(EpgSourceTargetPolicy.IsBlocked(IPAddress.Parse("2001:4860:4860::8888")));
        }

        [Fact]
        public async Task CallerCancellationPropagates()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                EpgSourceTargetPolicy.ValidateAsync(
                    "http://93.184.216.34/guide.xml",
                    cancellation.Token));
        }
    }
}
