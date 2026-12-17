namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>One entry of the reseller owner filter: the account and the name it is drawn by.</summary>
    public sealed record ResellerSubscriptionOwnerResponse
    {
        /// <summary>Identifier of the owner, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Login name of the owner.</summary>
        public required string Username { get; init; }
    }
}
