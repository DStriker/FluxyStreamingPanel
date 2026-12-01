namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// How many live connections one reseller's subscriptions carry, and how many distinct
    /// accounts own them.
    /// </summary>
    /// <remarks>
    /// A projection shaped for one query: the reseller dashboard asks about one reseller at a
    /// time, and this row is the single grouped read that answers both figures at once rather than
    /// a count per subscription.
    /// </remarks>
    public sealed record ResellerConnectionCountRow
    {
        /// <summary>How many live connections the reseller's subscriptions carry.</summary>
        public required int ConnectionCount { get; init; }

        /// <summary>
        /// How many distinct accounts own those connections - one viewer with two connections
        /// counts once.
        /// </summary>
        public required int UserCount { get; init; }
    }
}
