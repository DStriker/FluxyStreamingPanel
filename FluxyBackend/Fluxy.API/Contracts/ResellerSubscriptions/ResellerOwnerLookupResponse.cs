namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// The answer to the reseller owner lookup: found for the caller itself or a client, and
    /// identically not-found for everything else.
    /// </summary>
    /// <remarks>
    /// Every miss carries the same shape - <c>found: false</c> with no identifier, no name and no
    /// role - so an administrator, another reseller and an unknown username are indistinguishable.
    /// </remarks>
    public sealed record ResellerOwnerLookupResponse
    {
        /// <summary>Whether the name resolved to an account this reseller may sell to.</summary>
        public required bool Found { get; init; }

        /// <summary>Identifier of the account, when it was found.</summary>
        public string? UserId { get; init; }

        /// <summary>Login name of the account, when it was found.</summary>
        public string? Username { get; init; }

        /// <summary>Level the account holds, as the enum member's name, when it was found.</summary>
        public string? Role { get; init; }
    }
}
