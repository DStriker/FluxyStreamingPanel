namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// What the reseller add-subscription form sends to issue one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only the fields a plan does not own.</b> The owner travels as a username because the
    /// form has no user list to pick from, and the plan is mandatory. The expiry, the connection
    /// ceiling, the formats, the bouquet set, the locks, the trial and restream flags and the
    /// issuer are deliberately absent: they are derived from the plan or stamped from the session,
    /// and a body that names one is not obeyed.
    /// </para>
    /// <para>
    /// No data annotations on purpose: framework validation runs before the action, so a body that
    /// failed one would never reach the antiforgery check.
    /// </para>
    /// </remarks>
    public sealed record CreateResellerSubscriptionRequest
    {
        /// <summary>Login name of the account the subscription belongs to.</summary>
        public string? OwnerUsername { get; init; }

        /// <summary>The tariff plan it is sold under, as a uuid. Required.</summary>
        public string? TariffPlanId { get; init; }

        /// <summary>The playlist service's identifier, or null to leave it off.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>MAG device's MAC, any case and either separator, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>Enigma2 device's MAC, any case and either separator, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Addresses it may be watched from. Empty means no restriction.</summary>
        public IReadOnlyList<string>? IpWhitelist { get; init; }

        /// <summary>User agents it may be watched with. Empty means no restriction.</summary>
        public IReadOnlyList<string>? UserAgentWhitelist { get; init; }

        /// <summary>The preferred server it is placed on, as a uuid, or null.</summary>
        public string? PreferredServerId { get; init; }
    }
}
