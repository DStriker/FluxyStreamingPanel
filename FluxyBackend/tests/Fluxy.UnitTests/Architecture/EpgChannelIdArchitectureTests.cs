using System.Text.RegularExpressions;

namespace Fluxy.UnitTests.Architecture
{
    /// <summary>
    /// Source-scanning architecture check: production code resolves XMLTV channel ids only
    /// through <c>IEpgChannelIdResolver</c>; a direct <c>EpgChannelId.For</c> call outside the
    /// resolver is forbidden. Test projects are exempt.
    /// </summary>
    public sealed partial class EpgChannelIdArchitectureTests
    {
        private static readonly string[] ProductionProjects =
        [
            "Fluxy.Core",
            "Fluxy.Application",
            "Fluxy.DataAccess",
            "Fluxy.API"
        ];

        [Fact]
        public void ProductionSourcesCallEpgChannelIdForOnlyInsideTheResolver()
        {
            var backendRoot = FindBackendRoot();
            var violations = new List<string>();
            var resolverFound = false;

            foreach (var project in ProductionProjects)
            {
                foreach (var file in EnumerateProductionSources(Path.Combine(backendRoot, project)))
                {
                    if (Path.GetFileName(file).Equals("EpgChannelIdResolver.cs", StringComparison.Ordinal))
                    {
                        resolverFound = true;
                        continue;
                    }

                    var source = File.ReadAllText(file);

                    if (DirectCallPattern().IsMatch(source))
                    {
                        violations.Add(Path.GetRelativePath(backendRoot, file));
                    }
                }
            }

            Assert.True(resolverFound, "EpgChannelIdResolver.cs must exist as the one permitted caller.");
            Assert.Empty(violations);
        }

        [Fact]
        public void TheResolverItselfCallsTheCanonicalHelper()
        {
            var backendRoot = FindBackendRoot();
            var resolverPath = Path.Combine(
                backendRoot,
                "Fluxy.Application",
                "Epg",
                "Services",
                "EpgChannelIdResolver.cs");

            Assert.True(File.Exists(resolverPath));
            Assert.Matches(DirectCallPattern(), File.ReadAllText(resolverPath));
        }

        private static string FindBackendRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "FluxyBackend.slnx")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException("Could not locate FluxyBackend.slnx above the test binary.");
        }

        private static IEnumerable<string> EnumerateProductionSources(string root)
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var relative = file[root.Length..];

                if (relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return file;
            }
        }

        [GeneratedRegex(@"EpgChannelId\.For\s*\(", RegexOptions.CultureInvariant)]
        private static partial Regex DirectCallPattern();
    }
}
