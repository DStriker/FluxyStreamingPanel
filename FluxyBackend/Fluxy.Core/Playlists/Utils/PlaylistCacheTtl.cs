namespace Fluxy.Core.Playlists.Utils
{
    /// <summary>
    /// The fixed server-side lifetime of a rendered playlist cache entry.
    /// </summary>
    /// <remarks>
    /// Five minutes, per the product specification. Invalidation is immediate through the
    /// document fingerprint in the cache key, so the TTL is only how long stale keys linger in
    /// Redis before expiring on their own.
    /// </remarks>
    public static class PlaylistCacheTtl
    {
        /// <summary>Seconds a rendered playlist body is kept.</summary>
        public const int Seconds = 300;

        /// <summary>Lifetime written when a rendered body is stored.</summary>
        public static TimeSpan Duration { get; } = TimeSpan.FromSeconds(Seconds);
    }
}
