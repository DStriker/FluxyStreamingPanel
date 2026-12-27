using Fluxy.Core.Epg.Outcomes;

namespace Fluxy.Core.Epg.Interfaces
{
    /// <summary>
    /// Fetches, unpacks and decodes one guide source address.
    /// </summary>
    /// <remarks>
    /// The seam the integration suite and the runtime smoke replace with declared bytes: the
    /// production implementation goes out to the network, and no test may call it against a
    /// real address.
    /// </remarks>
    public interface IEpgSourceFetcher
    {
        /// <summary>
        /// Fetches one source address, enforces the target policy and caps, and returns the
        /// decoded XML text or a failure category.
        /// </summary>
        /// <param name="sourceUrl">Absolute http(s) address configured on the source.</param>
        /// <param name="cancellationToken">Token to cancel the fetch.</param>
        /// <returns>The outcome; external and format failures are outcomes, not exceptions.</returns>
        Task<EpgSourceFetchOutcome> FetchAsync(
            string sourceUrl,
            CancellationToken cancellationToken = default);
    }
}
