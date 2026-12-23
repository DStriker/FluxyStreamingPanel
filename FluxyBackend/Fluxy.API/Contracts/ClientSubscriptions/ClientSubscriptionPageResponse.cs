namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>One page of the caller's own subscriptions.</summary>
    public sealed record ClientSubscriptionPageResponse
    {
        /// <summary>The subscriptions this page holds, in the requested order.</summary>
        public required IReadOnlyList<ClientSubscriptionItemResponse> Items { get; init; }

        /// <summary>How many subscriptions the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many subscriptions one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
