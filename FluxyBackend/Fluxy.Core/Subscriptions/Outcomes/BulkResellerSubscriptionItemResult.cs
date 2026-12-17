using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.Outcomes
{
    /// <summary>
    /// How one row inside a reseller bulk run ended: which operation's verdict it carries, what
    /// was refused, and what it charged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately not <see cref="BulkSubscriptionItemResult"/>: that row's
    /// <c>Action</c> is the admin <see cref="SubscriptionAction"/>, which has no
    /// <see cref="ResellerSubscriptionAction.InsufficientCredits"/> member and must not grow
    /// one. A reseller row can be refused for a balance the admin path never pays.
    /// </para>
    /// <para>
    /// <see cref="CreditsCharged"/> is per row rather than for the run, because a bulk prolong
    /// charges row by row and some rows in one selection may be unaffordable while the rest
    /// succeed.
    /// </para>
    /// </remarks>
    public sealed record BulkResellerSubscriptionItemResult
    {
        /// <summary>The subscription this entry is about.</summary>
        public required Guid SubscriptionId { get; init; }

        /// <summary>How that row ended.</summary>
        public required ResellerSubscriptionAction Action { get; init; }

        /// <summary>Rejected fields, when the input was the problem.</summary>
        public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

        /// <summary>Settings the operation cleared, or null when nothing was cleared.</summary>
        public IReadOnlyList<SubscriptionBulkWarning>? Warnings { get; init; }

        /// <summary>Credits this row charged; zero when it charged nothing.</summary>
        public int CreditsCharged { get; init; }
    }
}
