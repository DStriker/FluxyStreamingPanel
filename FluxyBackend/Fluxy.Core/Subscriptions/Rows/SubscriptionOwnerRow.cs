namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// One entry of the reseller list's owner filter: the account a subscription belongs to and
    /// the name it is drawn by.
    /// </summary>
    /// <remarks>
    /// A projection shaped for one query, and nothing else - it never reaches a response as it
    /// is. It is the distinct owner set of the caller's own rows, which is what keeps the filter
    /// from offering an account the caller has never issued to.
    /// </remarks>
    public sealed record SubscriptionOwnerRow
    {
        /// <summary>Identifier of the owner.</summary>
        public required Guid Id { get; init; }

        /// <summary>Login name of the owner.</summary>
        public required string Username { get; init; }
    }
}
