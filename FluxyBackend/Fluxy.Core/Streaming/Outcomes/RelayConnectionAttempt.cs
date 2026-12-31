using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The result of trying to open an active relay connection slot for one subscription.
    /// </summary>
    public sealed record RelayConnectionAttempt
    {
        /// <summary>Whether the connection row was inserted and registered.</summary>
        public required bool Opened { get; init; }

        /// <summary>Identifier of the inserted connection row, when opened.</summary>
        public Guid? ConnectionId { get; init; }

        /// <summary>Failure reason when the attempt was refused for the active ceiling.</summary>
        public ApiRequestFailureReason? FailureReason { get; init; }

        /// <summary>A connection row was opened.</summary>
        public static RelayConnectionAttempt Open(Guid connectionId)
            => new() { Opened = true, ConnectionId = connectionId };

        /// <summary>The subscription already held the maximum number of live connections.</summary>
        public static RelayConnectionAttempt LimitReached()
            => new()
            {
                Opened = false,
                FailureReason = ApiRequestFailureReason.TooManyConnections
            };
    }
}
