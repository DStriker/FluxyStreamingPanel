using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// The failure reasons the stream endpoints record, mapped once so the service and the
    /// controller never disagree about one refusal.
    /// </summary>
    public static class RelayFailureReasons
    {
        /// <summary>Unknown, foreign, inactive or non-visible target, and malformed identifiers.</summary>
        public static ApiRequestFailureReason UnknownTarget =>
            ApiRequestFailureReason.UnknownId;

        /// <summary>Invalid access/stream type/plan capability or a deferred P3b stream kind.</summary>
        public static ApiRequestFailureReason AuthFailed =>
            ApiRequestFailureReason.AuthFailed;

        /// <summary>The active-connection ceiling refused the relay.</summary>
        public static ApiRequestFailureReason TooManyConnections =>
            ApiRequestFailureReason.TooManyConnections;

        /// <summary>A valid visible relay/redirect target with no working or valid source.</summary>
        public static ApiRequestFailureReason StreamUnavailable =>
            ApiRequestFailureReason.StreamUnavailable;
    }
}
