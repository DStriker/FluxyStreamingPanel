using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.Outcomes
{
    /// <summary>
    /// The outcome of one reseller operation on a subscription: which
    /// <see cref="ResellerSubscriptionAction"/> ended it, which subscription it was about, what
    /// was refused when the input was the problem, and what the operation charged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Errors"/> is keyed by the C# name of the property the service rejected, the
    /// convention every other service here follows; the transport turns those into the camelCase
    /// names a form reads.
    /// </para>
    /// <para>
    /// <see cref="Cost"/> is the credits the operation actually charged - null for an operation
    /// that cannot charge (a patch or a not-found), zero for a zero-cost plan, and the plan's
    /// price for a charged create or prolong. It is the service's statement of what the balance
    /// movement was, not a second reading of the plan.
    /// </para>
    /// </remarks>
    public sealed record ResellerSubscriptionOutcome
    {
        /// <summary>How the operation ended.</summary>
        public required ResellerSubscriptionAction Action { get; init; }

        /// <summary>
        /// Subscription the operation was about. <see cref="Guid.Empty"/> for an outcome that
        /// never reached a row, such as a refusal made from the body alone.
        /// </summary>
        public Guid SubscriptionId { get; init; }

        /// <summary>Rejected fields, when the input was the problem.</summary>
        public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

        /// <summary>Credits the operation charged, or null when it charged nothing by nature.</summary>
        public int? Cost { get; init; }

        /// <summary>
        /// The playlist id the generator minted, for the generator's own answer and nothing else.
        /// </summary>
        public string? PlaylistId { get; init; }
    }
}
