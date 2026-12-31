using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The facts one relay connection row is opened with.
    /// </summary>
    public sealed record RelayConnectionRequest
    {
        /// <summary>Subscription the connection belongs to.</summary>
        public required Guid SubscriptionId { get; init; }

        /// <summary>Which medium the connection delivers.</summary>
        public required ConnectionStreamKind StreamKind { get; init; }

        /// <summary>Opaque identifier of the stream, VOD item or episode.</summary>
        public required Guid StreamId { get; init; }

        /// <summary>Client address resolved by the guard.</summary>
        public required string Ip { get; init; }

        /// <summary>User agent the request presented, or null.</summary>
        public string? UserAgent { get; init; }

        /// <summary>Effective active-connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>Current generated stream process identifier when known, or null.</summary>
        public int? BroadcastPid { get; init; }
    }
}
