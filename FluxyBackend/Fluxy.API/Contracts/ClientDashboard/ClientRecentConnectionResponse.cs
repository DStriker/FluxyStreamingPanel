namespace Fluxy.API.Contracts.ClientDashboard
{
    /// <summary>
    /// One of the caller's newest connections in the client dashboard preview.
    /// </summary>
    /// <remarks>
    /// Stream id, server id and name, address, user agent, country, provider and broadcast
    /// process id are deliberately absent: the preview names what was watched and when.
    /// </remarks>
    public sealed record ClientRecentConnectionResponse
    {
        /// <summary>Identifier of the connection, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Identifier of the subscription it was made under, as text.</summary>
        public required string SubscriptionId { get; init; }

        /// <summary>The medium: <c>video</c> or <c>audio</c>.</summary>
        public required string StreamKind { get; init; }

        /// <summary>Name of the stream, or null when the row it named is gone.</summary>
        public string? StreamTitle { get; init; }

        /// <summary>When the session opened.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>When it finished, or null while it is still live.</summary>
        public DateTimeOffset? EndedAt { get; init; }
    }
}
