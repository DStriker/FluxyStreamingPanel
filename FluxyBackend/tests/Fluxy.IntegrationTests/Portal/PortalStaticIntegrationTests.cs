using System.Net;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// /c/ static hosting of the copied Xtream_main frontend: redirect, index no-store, asset
    /// cache, licence/provenance, no listing, traversal refused and no auth/guard.
    /// </summary>
    public sealed class PortalStaticIntegrationTests : IntegrationTestBase
    {
        public PortalStaticIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task RootRedirectsToSlashAndEntryIsServedNoStoreWithoutAuth()
        {
            var ct = TestContext.Current.CancellationToken;

            using (var root = await Client.GetAsync("/c", ct))
            {
                Assert.Equal(HttpStatusCode.Found, root.StatusCode);
                Assert.Equal("/c/", root.Headers.Location?.ToString());
            }

            using (var index = await Client.GetAsync("/c/", ct))
            {
                Assert.Equal(HttpStatusCode.OK, index.StatusCode);
                Assert.Equal("text/html", index.Content.Headers.ContentType?.MediaType);
                Assert.True(index.Headers.CacheControl?.NoStore ?? false);
                var html = await index.Content.ReadAsStringAsync(ct);
                Assert.Contains("<html", html, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("xpcom.common.js", html, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public async Task AssetsAreCacheableLicenseAndProvenanceArePresent()
        {
            var ct = TestContext.Current.CancellationToken;

            using (var script = await Client.GetAsync("/c/xpcom.common.js", ct))
            {
                Assert.Equal(HttpStatusCode.OK, script.StatusCode);
                Assert.Equal("public, max-age=3600", script.Headers.CacheControl?.ToString());
                var text = await script.Content.ReadAsStringAsync(ct);
                Assert.Contains("this.ajax_loader = '/portal';", text);
                Assert.DoesNotContain("this.ajax_loader = this.portal_protocol+'://'+this.portal_ip+'/portal.php';", text);
            }

            using (var css = await Client.GetAsync("/c/template/default/account.css", ct))
            {
                Assert.Equal(HttpStatusCode.OK, css.StatusCode);
                Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);
                Assert.Equal("public, max-age=3600", css.Headers.CacheControl?.ToString());
            }

            using (var license = await Client.GetAsync("/c/LICENSE", ct))
            {
                Assert.Equal(HttpStatusCode.OK, license.StatusCode);
                var text = await license.Content.ReadAsStringAsync(ct);
                Assert.Contains("GNU GENERAL PUBLIC LICENSE", text, StringComparison.OrdinalIgnoreCase);
            }

            using (var notice = await Client.GetAsync("/c/NOTICE", ct))
            {
                Assert.Equal(HttpStatusCode.OK, notice.StatusCode);
                var text = await notice.Content.ReadAsStringAsync(ct);
                Assert.Contains("e39f9e085e73318d5e3208063889e63ac332efa1", text);
                Assert.Contains("GPL-3.0", text);
                Assert.Contains("Apache-2.0", text);
            }

            using (var provenance = await Client.GetAsync("/c/PROVENANCE.md", ct))
            {
                Assert.Equal(HttpStatusCode.OK, provenance.StatusCode);
                var text = await provenance.Content.ReadAsStringAsync(ct);
                Assert.Contains("2027-01-01", text);
                Assert.Contains("legal", text, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public async Task MissingFilesDirectoryListingsAndTraversalAreNotServed()
        {
            var ct = TestContext.Current.CancellationToken;

            using (var missing = await Client.GetAsync("/c/does-not-exist-xyz.txt", ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            }

            using (var listing = await Client.GetAsync("/c/template/default/", ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, listing.StatusCode);
                var text = await listing.Content.ReadAsStringAsync(ct);
                Assert.DoesNotContain("account.css", text, StringComparison.Ordinal);
            }

            foreach (var path in new[]
            {
                "/c/%2e%2e/appsettings.json",
                "/c/..%2fappsettings.json",
                "/c/%2e%2e%2f%2e%2e%2fappsettings.json"
            })
            {
                using var traversal = await Client.GetAsync(path, ct);
                var body = await traversal.Content.ReadAsStringAsync(ct);
                Assert.NotEqual(HttpStatusCode.OK, traversal.StatusCode);
                Assert.DoesNotContain("\"Logging\"", body, StringComparison.Ordinal);
            }
        }
    }
}
