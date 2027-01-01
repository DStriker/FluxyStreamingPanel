using Fluxy.Application.Portal.Utils;
using Fluxy.Core.Servers.Models;

namespace Fluxy.UnitTests.Portal
{
    /// <summary>Validation of the portal create_link cmd URL and its allowed hosts.</summary>
    public sealed class PortalCmdTests
    {
        private static readonly Guid Target = Guid.Parse("11111111-2222-3333-4444-555555555555");

        [Theory]
        [InlineData("itv", "/ch/", "http://localhost/ch/{0}")]
        [InlineData("vod", "/vod/", "https://127.0.0.1/vod/{0}")]
        [InlineData("series", "/episode/", "http://example.test:5159/episode/{0}")]
        public void ValidLocalCommandsParseForTheirType(string type, string _, string template)
        {
            var cmd = string.Format(template, Guid.Parse("11111111-2222-3333-4444-555555555555"));

            Assert.True(PortalCmd.TryParseTarget(cmd, type, out var id));
            Assert.Equal(Guid.Parse("11111111-2222-3333-4444-555555555555"), id);
            Assert.True(PortalCmd.IsAllowedHost(cmd, "example.test:5159", null));
        }

        [Theory]
        [InlineData("itv", "http://localhost/vod/11111111-2222-3333-4444-555555555555")]
        [InlineData("vod", "http://localhost/ch/11111111-2222-3333-4444-555555555555")]
        [InlineData("series", "http://localhost/vod/11111111-2222-3333-4444-555555555555")]
        [InlineData("itv", "http://localhost/ch/not-a-guid")]
        [InlineData("itv", "ftp://localhost/ch/11111111-2222-3333-4444-555555555555")]
        [InlineData("itv", "http://user@localhost/ch/11111111-2222-3333-4444-555555555555")]
        [InlineData("itv", "http://localhost/ch/11111111-2222-3333-4444-555555555555?x=1")]
        [InlineData("itv", "http://localhost/ch/11111111-2222-3333-4444-555555555555#frag")]
        [InlineData("itv", "http://localhost/ch/11111111-2222-3333-4444-555555555555/extra")]
        [InlineData("itv", "relative/ch/11111111-2222-3333-4444-555555555555")]
        [InlineData("itv", null)]
        public void InvalidCommandsAreRejected(string type, string? cmd)
        {
            Assert.False(PortalCmd.TryParseTarget(cmd, type, out _));
        }

        [Fact]
        public void HostCheckUsesTrustedForwardedAuthorityOnly()
        {
            var target = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var publicCmd = $"http://public.example/ch/{target}";
            var localCmd = $"http://localhost/ch/{target}";
            string[] trusted = ["203.0.113.10"];

            // Trusted proxy: the forwarded host is the authority both the check and URL use.
            Assert.True(PortalCmd.IsAllowedHostForRequest(
                publicCmd, "203.0.113.10", "internal:5159", "http", "public.example", "https", trusted, null));
            Assert.False(PortalCmd.IsAllowedHostForRequest(
                $"http://internal/ch/{target}", "203.0.113.10", "internal:5159", "http", "public.example", "https", trusted, null));

            // Untrusted peer: forwarded headers are ignored and only the request Host (or locals)
            // are allowed.
            Assert.False(PortalCmd.IsAllowedHostForRequest(
                publicCmd, "198.51.100.5", "internal:5159", "http", "public.example", "https", trusted, null));
            Assert.True(PortalCmd.IsAllowedHostForRequest(
                $"http://internal/ch/{target}", "198.51.100.5", "internal:5159", "http", "public.example", "https", trusted, null));
            Assert.True(PortalCmd.IsAllowedHostForRequest(
                localCmd, "198.51.100.5", "internal:5159", "http", "public.example", "https", trusted, null));
        }

        [Fact]
        public void HostsMustBeLocalLoopbackRequestOrMainServer()
        {
            var main = new Server
            {
                Id = Guid.NewGuid(),
                Name = "Main server",
                Ip = "10.0.0.5",
                Port = 5159,
                ClientCount = 1,
                OsName = "linux",
                NetworkInterface = "eth0",
                Latency = 0,
                Status = Fluxy.Core.Servers.Enums.ServerStatus.Active,
                GuaranteedSpeedKbps = 0,
                TimeshiftOnly = false,
                Hostname = "main.example",
                CountryCodes = [],
                IsMain = true,
                CreatedAt = DateTimeOffset.UtcNow
            };

            Assert.True(PortalCmd.IsAllowedHost("http://localhost/x", null, null));
            Assert.True(PortalCmd.IsAllowedHost("http://[::1]/x", null, null));
            Assert.True(PortalCmd.IsAllowedHost("http://127.0.0.2/x", null, null));
            Assert.True(PortalCmd.IsAllowedHost("http://request.test/x", "request.test:5159", null));
            Assert.True(PortalCmd.IsAllowedHost("http://10.0.0.5/x", null, main));
            Assert.True(PortalCmd.IsAllowedHost("http://main.example/x", null, main));
            Assert.True(PortalCmd.IsAllowedHost("http://main server/x", null, main) == false);
            Assert.False(PortalCmd.IsAllowedHost("http://evil.example/x", "request.test", main));
            Assert.False(PortalCmd.IsAllowedHost("http://10.0.0.6/x", null, main));
        }
    }
}
