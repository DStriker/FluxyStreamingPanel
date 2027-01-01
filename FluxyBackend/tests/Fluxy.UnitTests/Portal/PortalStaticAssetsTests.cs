using System.Security.Cryptography;

namespace Fluxy.UnitTests.Portal
{
    /// <summary>
    /// Static assertions on the copied Xtream_main portal frontend tree: presence, provenance,
    /// licence hash and the single API-base modification.
    /// </summary>
    public sealed class PortalStaticAssetsTests
    {
        private const string ExpectedLicenseSha256 =
            "EB5C8A6507AE3B4D9B36E5028348AEB475E752FA851CC29769EE2217EF5B1AE6";

        private static string AssetRoot
        {
            get
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);

                while (directory is not null)
                {
                    var candidate = Path.Combine(directory.FullName, "FluxyBackend", "Fluxy.API", "wwwroot", "c");

                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }

                    directory = directory.Parent;
                }

                throw new DirectoryNotFoundException("Could not locate FluxyBackend/Fluxy.API/wwwroot/c.");
            }
        }

        [Fact]
        public void CopiedTreeContainsEntryAssetsLicenseNoticeAndProvenance()
        {
            var root = AssetRoot;

            Assert.True(File.Exists(Path.Combine(root, "index.html")));
            Assert.True(File.Exists(Path.Combine(root, "xpcom.common.js")));
            Assert.True(File.Exists(Path.Combine(root, "LICENSE")));
            Assert.True(File.Exists(Path.Combine(root, "NOTICE")));
            Assert.True(File.Exists(Path.Combine(root, "PROVENANCE.md")));
            Assert.True(Directory.Exists(Path.Combine(root, "template")));
            Assert.True(Directory.Exists(Path.Combine(root, "external")));
            Assert.True(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length >= 4600);
        }

        [Fact]
        public void UpstreamLicenseIsPreservedVerbatim()
        {
            var bytes = File.ReadAllBytes(Path.Combine(AssetRoot, "LICENSE"));
            var hash = Convert.ToHexString(SHA256.HashData(bytes));

            Assert.Equal(35281, bytes.Length);
            Assert.Equal(ExpectedLicenseSha256, hash);
        }

        [Fact]
        public void ProvenanceRecordsCommitOwnerDecisionAndLegalRisk()
        {
            var provenance = File.ReadAllText(Path.Combine(AssetRoot, "PROVENANCE.md"));
            var notice = File.ReadAllText(Path.Combine(AssetRoot, "NOTICE"));

            foreach (var text in new[] { provenance, notice })
            {
                Assert.Contains("e39f9e085e73318d5e3208063889e63ac332efa1", text);
                Assert.Contains("2027-01-01", text);
                Assert.Contains("GPL-3.0", text);
                Assert.Contains("Apache-2.0", text);
                Assert.Contains("legal", text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("wwwdir/c", text);
            }
        }

        [Fact]
        public void OnlyTheOneLineApiBaseChangeWasApplied()
        {
            var script = File.ReadAllText(Path.Combine(AssetRoot, "xpcom.common.js"));

            Assert.Contains("this.ajax_loader = '/portal';", script);
            Assert.DoesNotContain("this.ajax_loader = this.portal_protocol+'://'+this.portal_ip+'/portal.php';", script);
        }

        [Fact]
        public void NoXtreamBackendOrPhpFilesWereCopied()
        {
            var root = AssetRoot;

            Assert.Empty(Directory.GetFiles(root, "*.php", SearchOption.AllDirectories));
            Assert.False(File.Exists(Path.Combine(root, "portal.php")));
        }
    }
}
