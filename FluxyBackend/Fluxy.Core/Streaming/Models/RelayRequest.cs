using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The validated request facts one public stream call needs after the guard resolved the
    /// subscription.
    /// </summary>
    public sealed record RelayRequest
    {
        /// <summary>Subscription resolved by the shared guard.</summary>
        public required Guid SubscriptionId { get; init; }

        /// <summary>Which content family the route names.</summary>
        public required RelayTargetKind TargetKind { get; init; }

        /// <summary>Raw target identifier from the route; parsed by the service.</summary>
        public required string TargetId { get; init; }

        /// <summary>
        /// Raw optional stream-type segment for live/audio routes, or null when absent and for
        /// VOD/series routes.
        /// </summary>
        public string? StreamType { get; init; }

        /// <summary>Raw <c>Range</c> header for VOD/series relay, or null when the client sent none.</summary>
        public string? RawRangeHeader { get; init; }

        /// <summary>Client address resolved by the guard, or the socket peer fallback.</summary>
        public required string ClientAddress { get; init; }

        /// <summary>Raw <c>User-Agent</c> header value, or null when absent.</summary>
        public string? UserAgent { get; init; }

        /// <summary>Raw <c>session</c> query value on an HLS playlist/segment request, or null.</summary>
        public string? Session { get; init; }

        /// <summary>Raw request query string of the initial HLS entry, used only to preserve access query names.</summary>
        public string? AccessQuery { get; init; }
    }
}
