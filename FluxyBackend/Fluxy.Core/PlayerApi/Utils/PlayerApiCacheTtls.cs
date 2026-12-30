namespace Fluxy.Core.PlayerApi.Utils
{
    /// <summary>
    /// Fixed server-side cache lifetimes for Player API responses: base info and EPG live for
    /// one minute; every list, category and info response lives for five.
    /// </summary>
    /// <remarks>
    /// The cache is TTL-only: there is no content-fingerprint invalidation. The public-API guard
    /// still runs before the cache, so a non-base response is never served to a subscription the
    /// guard refused; base info accepted for an inactive subscription may be up to one minute
    /// stale.
    /// </remarks>
    public static class PlayerApiCacheTtls
    {
        /// <summary>Seconds base info is kept.</summary>
        public const int BaseInfoSeconds = 60;

        /// <summary>Seconds full and short EPG responses are kept.</summary>
        public const int GuideSeconds = 60;

        /// <summary>Seconds every other Player API response is kept.</summary>
        public const int ContentSeconds = 300;

        /// <summary>TTL of base info.</summary>
        public static TimeSpan BaseInfo { get; } = TimeSpan.FromSeconds(BaseInfoSeconds);

        /// <summary>TTL of full and short EPG responses.</summary>
        public static TimeSpan Guide { get; } = TimeSpan.FromSeconds(GuideSeconds);

        /// <summary>TTL of lists, categories and content info.</summary>
        public static TimeSpan Content { get; } = TimeSpan.FromSeconds(ContentSeconds);
    }
}
