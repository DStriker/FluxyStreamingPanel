namespace Fluxy.Core.Subscriptions.Commands
{
    /// <summary>
    /// What a reseller bulk request carries: the operation as its wire name, the rows it names,
    /// and the one value a server change writes.
    /// </summary>
    /// <remarks>
    /// <b>The action stays text.</b> The reseller allowlist is a rule of the service, and the
    /// four admin-only names must be refused by name before any row is read - a typed enum
    /// could only carry names that already passed the gate, so the refusal could never be
    /// written down. The service resolves the text with <c>ResellerSubscriptionRules</c>.
    /// </remarks>
    public sealed record ResellerBulkSubscriptionOperation
    {
        /// <summary>The operation as the client spelled it, or null when it named none.</summary>
        public string? Action { get; init; }

        /// <summary>The subscriptions to act on. Duplicates collapse; one to a page are accepted.</summary>
        public required IReadOnlyList<Guid> SubscriptionIds { get; init; }

        /// <summary>Destination server of a <c>change-server</c>, or null.</summary>
        public Guid? ServerId { get; init; }
    }
}
