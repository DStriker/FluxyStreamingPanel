using Fluxy.API.Contracts.Common;
using Fluxy.Core.Epg.Outcomes;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.API.Contracts.Epg
{
    /// <summary>
    /// The one place a refresh outcome becomes the manual reload's codes, fallback sentences and
    /// body shapes.
    /// </summary>
    /// <remarks>
    /// The service knows nothing about HTTP: it answers a completed sweep summary or the
    /// in-progress outcome, and this class names the codes and carries the aggregate counts and
    /// the safe per-source failure list into <see cref="AdminEpgReloadResponse"/>. The internal
    /// <c>ProgrammesIgnored</c> summary count is logs-only and deliberately not mapped. The
    /// controller owns the status code.
    /// </remarks>
    public static class EpgReloadResponses
    {
        /// <summary>Code reported once a manual sweep completed, with or without failed sources.</summary>
        public const string CompletedCode = "epg_reload_completed";

        /// <summary>Code reported when another sweep already holds the shared sweep gate.</summary>
        public const string InProgressCode = "epg_reload_in_progress";

        /// <summary>Fallback sentence for a completed sweep.</summary>
        public const string CompletedMessage = "The programme guide refresh has finished.";

        /// <summary>Fallback sentence for a request refused because another sweep holds the gate.</summary>
        public const string InProgressMessage =
            "Another guide refresh is already running. Try again in a moment.";

        /// <summary>
        /// Builds the 200 body carrying a completed sweep's aggregate counts and safe per-source
        /// failure list. <c>ProgrammesIgnored</c> is internal/log-only and never mapped here;
        /// <c>RowsPruned</c> already combines stale and unused-channel cleanup deletes.
        /// </summary>
        /// <param name="summary">The sweep summary the service answered with.</param>
        public static AdminEpgReloadResponse Completed(EpgRefreshSummary summary) => new()
        {
            Code = CompletedCode,
            Message = CompletedMessage,
            SourcesConsidered = summary.SourcesConsidered,
            SourcesRefreshed = summary.SourcesRefreshed,
            SourcesFailed = summary.SourcesFailed,
            ProgrammesStored = summary.ProgrammesStored,
            ProgrammesSkipped = summary.ProgrammesSkipped,
            RowsPruned = summary.RowsPruned,
            FailedSources = summary.FailedSources
                .Select(failure => new AdminEpgReloadFailureResponse
                {
                    Id = failure.SourceId.ToString(),
                    Name = failure.SourceName,
                    Code = EpgRefreshFailureCodes.WireName(failure.Failure)
                })
                .ToList()
        };

        /// <summary>Builds the 409 body for an in-progress refusal, with no failure list.</summary>
        public static MessageResponse InProgress() => new()
        {
            Code = InProgressCode,
            Message = InProgressMessage
        };
    }
}
