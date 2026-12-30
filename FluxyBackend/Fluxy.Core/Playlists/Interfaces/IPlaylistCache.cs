namespace Fluxy.Core.Playlists.Interfaces
{
    /// <summary>
    /// Fail-open Redis cache for rendered playlist bodies.
    /// </summary>
    /// <remarks>
    /// The key is owned by the caller and already carries the host, format, stream type and
    /// document fingerprint. A read/write failure is treated as a miss (the body is rendered and
    /// still returned); a builder exception propagates. Only successful rendered strings are
    /// stored - refusals never reach the cache - so nothing is ever negatively cached.
    /// </remarks>
    public interface IPlaylistCache
    {
        /// <summary>
        /// Returns the cached body for <paramref name="key"/>, or renders and stores it for
        /// <paramref name="ttl"/>.
        /// </summary>
        /// <param name="key">Full cache key, including the versioned prefix.</param>
        /// <param name="ttl">Lifetime written when the body is stored.</param>
        /// <param name="build">Builder producing the rendered body.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<string> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string>> build,
            CancellationToken cancellationToken = default);
    }
}
