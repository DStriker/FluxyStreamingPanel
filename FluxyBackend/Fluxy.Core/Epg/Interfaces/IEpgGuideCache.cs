namespace Fluxy.Core.Epg.Interfaces
{
    /// <summary>
    /// Keeps built guide documents under their fingerprint key, failing open when the store
    /// cannot help.
    /// </summary>
    /// <remarks>
    /// The caller composes the fully qualified key; the implementation owns TTL, single-flight
    /// building and fail-open degradation. A cache failure never fails a request: the builder's
    /// value is returned instead.
    /// </remarks>
    public interface IEpgGuideCache
    {
        /// <summary>
        /// Returns the cached XML for <paramref name="key"/> or builds and stores it.
        /// </summary>
        /// <param name="key">Fully composed cache key.</param>
        /// <param name="build">Builds the XML on a cache miss.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The cached or freshly built XML document.</returns>
        Task<string> GetOrAddAsync(
            string key,
            Func<CancellationToken, Task<string>> build,
            CancellationToken cancellationToken = default);
    }
}
