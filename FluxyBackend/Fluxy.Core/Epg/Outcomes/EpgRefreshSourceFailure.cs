using Fluxy.Core.Epg.Enums;

namespace Fluxy.Core.Epg.Outcomes
{
    /// <summary>
    /// One guide source that failed at fetch, parse or persistence during a refresh sweep.
    /// </summary>
    /// <remarks>
    /// Only the safe facts travel: the source identifier, its stored display name and the
    /// failure category. The URL, the raw guide, exception text and the target's resolved
    /// address are deliberately absent - those belong to the server log, never to a response or
    /// an operator-facing detail line. A prune failure is not recorded here: it is logged and
    /// leaves the source's guide data untouched.
    /// </remarks>
    public sealed record EpgRefreshSourceFailure
    {
        /// <summary>Identifier of the source that failed.</summary>
        public required Guid SourceId { get; init; }

        /// <summary>Display name the source is stored under.</summary>
        public required string SourceName { get; init; }

        /// <summary>Category of the failure at fetch, parse or persistence.</summary>
        public required EpgRefreshFailure Failure { get; init; }
    }
}
