using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.Outcomes
{
    /// <summary>
    /// The outcome of a reseller bulk run: the operation it asked for when that could be
    /// resolved, the body refusals when it could not, and one entry per identifier otherwise.
    /// </summary>
    /// <remarks>
    /// A body refusal is answered here rather than by the transport because the allowlist is a
    /// rule - the four admin-only actions are refused by name before any row is read - and the
    /// service is where that rule lives. <see cref="Items"/> is empty exactly when
    /// <see cref="Errors"/> is not.
    /// </remarks>
    public sealed record BulkResellerSubscriptionOutcome
    {
        /// <summary>The operation the body named, or null when it named none that is allowed.</summary>
        public ResellerBulkAction? Action { get; init; }

        /// <summary>Body refusals, keyed by the C# name of the field that broke the rule.</summary>
        public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

        /// <summary>One entry per identifier, in the order it was named. Empty on a body refusal.</summary>
        public required IReadOnlyList<BulkResellerSubscriptionItemResult> Items { get; init; }
    }
}
