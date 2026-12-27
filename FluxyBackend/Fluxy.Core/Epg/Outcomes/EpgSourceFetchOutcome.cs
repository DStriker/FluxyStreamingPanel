using Fluxy.Core.Epg.Enums;

namespace Fluxy.Core.Epg.Outcomes
{
    /// <summary>
    /// The outcome of fetching and decoding one guide source: the decoded XML text, or the
    /// category of the refusal.
    /// </summary>
    /// <remarks>
    /// On success <see cref="Xml"/> is the decoded, decompressed XML text parsed transiently by
    /// the refresher and is never stored in <c>epg_sources.raw_data</c>. On failure
    /// <see cref="Xml"/> is null and <see cref="Failure"/> names the cause.
    /// </remarks>
    public sealed record EpgSourceFetchOutcome
    {
        /// <summary>Whether the source was fetched, unpacked and decoded.</summary>
        public required bool Succeeded { get; init; }

        /// <summary>Decoded XML text when the fetch succeeded, otherwise null; never stored.</summary>
        public string? Xml { get; init; }

        /// <summary>The refusal category when the fetch failed, otherwise null.</summary>
        public EpgRefreshFailure? Failure { get; init; }
    }
}
