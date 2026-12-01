using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// One of the reseller's active subscriptions, as the dashboard's expiry list draws it.
    /// </summary>
    /// <remarks>
    /// A projection of <c>SubscriptionListItem</c>: the owner's name, the expiry, the computed
    /// state and the two connection numbers are all the card shows, so nothing else of the list
    /// row travels with it.
    /// </remarks>
    public sealed record ResellerDashboardSubscriptionItem
    {
        /// <summary>Identifier of the subscription.</summary>
        public required Guid Id { get; init; }

        /// <summary>Login name of the subscription's owner.</summary>
        public required string OwnerUsername { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public required DateTimeOffset? ExpireAt { get; init; }

        /// <summary>The computed state: expired &gt; blocked &gt; trial &gt; active.</summary>
        public required SubscriptionStatus Status { get; init; }

        /// <summary>How many connections are running under it right now.</summary>
        public required int ActiveConnectionCount { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public required int? MaxConnections { get; init; }
    }
}
