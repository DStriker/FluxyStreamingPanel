namespace Fluxy.Core.PlayerApi.Interfaces
{
    /// <summary>
    /// Fail-open Redis cache for built Player API JSON responses.
    /// </summary>
    /// <remarks>
    /// The key is owned by the caller. A read/write failure is treated as a miss (the value is
    /// built and still returned); a builder exception propagates. A null result - content not
    /// found - is returned to the caller and never stored, so misses are not negatively cached.
    /// </remarks>
    public interface IPlayerApiCache
    {
        /// <summary>
        /// Returns the cached JSON for <paramref name="key"/>, or builds it and stores the
        /// successful value for <paramref name="ttl"/>.
        /// </summary>
        /// <param name="key">Full cache key, including the versioned prefix.</param>
        /// <param name="ttl">Lifetime written when the value is stored.</param>
        /// <param name="build">Builder producing the JSON, or null for a content miss.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<string?> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string?>> build,
            CancellationToken cancellationToken = default);
    }
}
