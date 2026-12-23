namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// One connection under the caller's own subscriptions, as the client log draws it.
    /// </summary>
    /// <remarks>
    /// Owner id, username, broadcast process id, stream id, server id, own subscription owner
    /// and reseller identifiers are deliberately absent.
    /// </remarks>
    public sealed record ClientConnectionLogItemResponse
    {
        /// <summary>Identifier of the connection, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Identifier of the subscription it was made under, as text.</summary>
        public required string SubscriptionId { get; init; }

        /// <summary>The medium: <c>video</c> or <c>audio</c>.</summary>
        public required string StreamKind { get; init; }

        /// <summary>Name of the stream, or null when the row it named is gone.</summary>
        public string? StreamTitle { get; init; }

        /// <summary>Name of the server that served the connection, or null.</summary>
        public string? ServerName { get; init; }

        /// <summary>Address the session came from.</summary>
        public required string Ip { get; init; }

        /// <summary>User agent the session presented, or null.</summary>
        public string? UserAgent { get; init; }

        /// <summary>Upper-case ISO alpha-2 country of the address, or null.</summary>
        public string? CountryCode { get; init; }

        /// <summary>Internet provider the address belongs to, or null.</summary>
        public string? Isp { get; init; }

        /// <summary>When the session opened.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>When it finished, or null while it is still live.</summary>
        public DateTimeOffset? EndedAt { get; init; }
    }
}
