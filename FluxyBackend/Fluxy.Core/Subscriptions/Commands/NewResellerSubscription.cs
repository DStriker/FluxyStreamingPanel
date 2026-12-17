namespace Fluxy.Core.Subscriptions.Commands
{
    /// <summary>
    /// Everything a reseller supplies to issue a subscription to itself or a client: the owner
    /// by typed username, the mandatory plan, and the fields a plan does not own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The owner travels as a username, not an identifier.</b> The reseller form has no user
    /// list to pick from, so a username is what the reseller actually has; the service resolves
    /// it against the same rule the lookup endpoint states - self or a <c>Client</c> - and
    /// re-resolves it on submit.
    /// </para>
    /// <para>
    /// <b>Every plan-owned field is absent on purpose.</b> The expiry, the connection ceiling,
    /// the formats, the bouquet set, the locks, the trial and restream flags and the issuer are
    /// derived from the plan or stamped from the session; a request that sent one is a request
    /// whose value is not stored.
    /// </para>
    /// </remarks>
    public sealed record NewResellerSubscription
    {
        /// <summary>Login name of the account the subscription belongs to.</summary>
        public required string OwnerUsername { get; init; }

        /// <summary>
        /// The tariff plan it is sold under. Required: a reseller always sells under a plan, and
        /// the service refuses a null under the plan field.
        /// </summary>
        public Guid? TariffPlanId { get; init; }

        /// <summary>The playlist service's identifier, or null to leave it off.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>MAG device's MAC, any case and either separator, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>Enigma2 device's MAC, any case and either separator, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Addresses it may be watched from. Empty means no restriction.</summary>
        public IReadOnlyList<string> IpWhitelist { get; init; } = [];

        /// <summary>User agents it may be watched with. Empty means no restriction.</summary>
        public IReadOnlyList<string> UserAgentWhitelist { get; init; } = [];

        /// <summary>The preferred server it is placed on, or null for any server.</summary>
        public Guid? PreferredServerId { get; init; }
    }
}
