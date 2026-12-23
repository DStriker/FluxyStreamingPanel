using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// One of the caller's newest streaming connections, across both media, as the client
    /// dashboard preview shows it.
    /// </summary>
    /// <remarks>
    /// Server, address, agent and process details are deliberately absent: the preview names
    /// what was watched and when, and leaves the evidence to the connection log screen.
    /// </remarks>
    public sealed record ClientRecentConnectionItem
    {
        /// <summary>Identifier of the connection.</summary>
        public required Guid Id { get; init; }

        /// <summary>Identifier of the subscription it was made under.</summary>
        public required Guid SubscriptionId { get; init; }

        /// <summary>Which medium the connection delivered.</summary>
        public required ConnectionStreamKind StreamKind { get; init; }

        /// <summary>Name of the stream, or null when the row it named is gone.</summary>
        public string? StreamTitle { get; init; }

        /// <summary>When the session opened.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>When it finished, or null while it is still live.</summary>
        public DateTimeOffset? EndedAt { get; init; }
    }
}
