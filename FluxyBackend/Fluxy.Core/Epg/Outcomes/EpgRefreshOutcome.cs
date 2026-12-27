using Fluxy.Core.Epg.Enums;

namespace Fluxy.Core.Epg.Outcomes
{
    /// <summary>
    /// The outcome of one manual refresh request: whether the sweep ran and, when it did, what
    /// it did.
    /// </summary>
    /// <remarks>
    /// The invariant is that <see cref="Summary"/> is non-null if and only if
    /// <see cref="Action"/> is <see cref="EpgRefreshAction.Completed"/>. An in-progress answer
    /// started no sweep, so it has nothing to summarize.
    /// </remarks>
    public sealed record EpgRefreshOutcome
    {
        /// <summary>How the request ended.</summary>
        public required EpgRefreshAction Action { get; init; }

        /// <summary>
        /// The sweep summary when the sweep completed - counts and the safe per-source failure
        /// list - otherwise null.
        /// </summary>
        public EpgRefreshSummary? Summary { get; init; }
    }
}
