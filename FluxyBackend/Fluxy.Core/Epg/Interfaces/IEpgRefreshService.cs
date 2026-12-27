using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Outcomes;

namespace Fluxy.Core.Epg.Interfaces
{
    /// <summary>
    /// Runs a forced whole-installation guide refresh on an administrator's behalf.
    /// </summary>
    /// <remarks>
    /// This is the manual reload seam the API names; the scheduled refresher keeps its own
    /// due-only entry point. Both paths share one sweep gate, so a manual request never runs
    /// beside a scheduled sweep. A forced sweep refreshes every source regardless of due state
    /// and regardless of the scheduler's enabled switch, and answers
    /// <see cref="EpgRefreshAction.InProgress"/> immediately when another sweep holds the gate.
    /// The completed summary carries the counts and a safe per-source failure list (source id,
    /// name and category) for fetch, parse and persistence failures.
    /// </remarks>
    public interface IEpgRefreshService
    {
        /// <summary>
        /// Refreshes every guide source and prunes every source, or answers in-progress when
        /// another sweep already holds the gate.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The completed sweep summary, or the in-progress outcome.</returns>
        Task<EpgRefreshOutcome> RefreshAllAsync(CancellationToken cancellationToken = default);
    }
}
