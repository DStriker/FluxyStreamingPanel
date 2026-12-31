using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The controller-facing result of one public stream request: a neutral refusal, a redirect,
    /// a 416 range answer, or a live stream session.
    /// </summary>
    public sealed record RelayOutcome
    {
        /// <summary>Which of the four answers this outcome is.</summary>
        public required RelayOutcomeKind Kind { get; init; }

        /// <summary>Failure reason recorded for a neutral refusal.</summary>
        public ApiRequestFailureReason? FailureReason { get; init; }

        /// <summary>Absolute http/https destination for a redirect outcome.</summary>
        public string? Location { get; init; }

        /// <summary>Connection row identifier carried by an HLS session redirect.</summary>
        public Guid? SessionConnectionId { get; init; }

        /// <summary>Session owning the upstream/file bytes when streaming.</summary>
        public RelaySession? Session { get; init; }

        /// <summary>Validated <c>Content-Range</c> for a 416 answer.</summary>
        public string? ContentRange { get; init; }

        /// <summary>A neutral refusal with one failure reason.</summary>
        public static RelayOutcome NotFound(ApiRequestFailureReason reason)
            => new() { Kind = RelayOutcomeKind.NotFound, FailureReason = reason };

        /// <summary>A neutral refusal that records no failure row (HLS session/playlist misses).</summary>
        public static RelayOutcome SilentNotFound()
            => new() { Kind = RelayOutcomeKind.NotFound, FailureReason = null };

        /// <summary>A 302 to the validated absolute destination.</summary>
        public static RelayOutcome Redirect(string location)
            => new() { Kind = RelayOutcomeKind.Redirect, Location = location };

        /// <summary>A ready stream session.</summary>
        public static RelayOutcome Stream(RelaySession session)
            => new() { Kind = RelayOutcomeKind.Stream, Session = session };

        /// <summary>A valid 416 with the validated <c>Content-Range</c>.</summary>
        public static RelayOutcome RangeNotSatisfiable(string contentRange)
            => new() { Kind = RelayOutcomeKind.RangeNotSatisfiable, ContentRange = contentRange };

        /// <summary>The internal relative 302 to the sessionized HLS URL for a connection.</summary>
        public static RelayOutcome SessionRedirect(Guid connectionId)
            => new() { Kind = RelayOutcomeKind.SessionRedirect, SessionConnectionId = connectionId };
    }
}
