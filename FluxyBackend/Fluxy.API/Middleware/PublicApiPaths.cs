namespace Fluxy.API.Middleware
{
    /// <summary>
    /// The exact public-API prefix list the shared guard protects.
    /// </summary>
    /// <remarks>
    /// A path matches a prefix when it equals the prefix or continues it with a slash; a sibling
    /// such as <c>/epgfoo</c> is not protected. This list is the backend middleware's single
    /// source. The frontend proxy allowlist in
    /// <c>FluxyFrontend/scripts/api-paths-audit-core.mjs</c> is a separate source cross-checked
    /// by docs and tests, not by shared code.
    /// </remarks>
    public static class PublicApiPaths
    {
        /// <summary>Every public-API prefix the shared guard applies to.</summary>
        public static IReadOnlyList<string> Prefixes { get; } =
        [
            "/epg",
            "/player_api",
            "/playlist",
            "/live",
            "/audio",
            "/vod",
            "/series",
            "/timeshift",
            "/portal"
        ];

        /// <summary>Whether a request path starts with a protected public-API prefix.</summary>
        /// <param name="path">Request path.</param>
        public static bool Matches(PathString path)
        {
            var value = path.Value;

            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            foreach (var prefix in Prefixes)
            {
                if (value.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
