namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// What a reseller changes about one of its subscriptions: the fields a plan does not own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The disallowed fields are declared on purpose, all nullable.</b> A field the contract
    /// did not declare would be silently dropped by model binding, and the specification requires
    /// a <i>named</i> refusal when a body sends one. Declaring them lets the handler see that the
    /// body carried one and refuse it by its camelCase name - the field is never written, it is
    /// only recognised as a request the reseller may not make. The plan and owner fields also act
    /// as the fence against a body that tries to reassign either.
    /// </para>
    /// <para>
    /// <b>The allowed fields are the allowlist.</b> Only <see cref="PlaylistId"/>,
    /// <see cref="MagMac"/>, <see cref="Enigma2Mac"/>, <see cref="IpWhitelist"/>,
    /// <see cref="UserAgentWhitelist"/>, <see cref="PreferredServerId"/> and
    /// <see cref="ClearPreferredServer"/> reach the command.
    /// </para>
    /// </remarks>
    public sealed record UpdateResellerSubscriptionRequest
    {
        /// <summary>New playlist id, empty to clear, null to keep.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>New MAG MAC, empty to clear, null to keep.</summary>
        public string? MagMac { get; init; }

        /// <summary>New Enigma2 MAC, empty to clear, null to keep.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>New addresses, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? IpWhitelist { get; init; }

        /// <summary>New user agents, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? UserAgentWhitelist { get; init; }

        /// <summary>The preferred server to attach, as a uuid, or null to leave it alone.</summary>
        public string? PreferredServerId { get; init; }

        /// <summary>True to null the preferred-server reference.</summary>
        public bool? ClearPreferredServer { get; init; }

        /// <summary>A plan the reseller may not set; refused by name when sent.</summary>
        public string? TariffPlanId { get; init; }

        /// <summary>A plan clear the reseller may not set; refused by name when sent.</summary>
        public bool? ClearTariffPlan { get; init; }

        /// <summary>An expiry the reseller may not set; refused by name when sent.</summary>
        public string? ExpireAt { get; init; }

        /// <summary>A ceiling the reseller may not set; refused by name when sent.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>A ceiling clear the reseller may not set; refused by name when sent.</summary>
        public bool? ClearMaxConnections { get; init; }

        /// <summary>Formats the reseller may not set; refused by name when sent.</summary>
        public IReadOnlyList<string>? OutputFormats { get; init; }

        /// <summary>Bouquets the reseller may not set; refused by name when sent.</summary>
        public IReadOnlyList<string>? BouquetIds { get; init; }

        /// <summary>A restream flag the reseller may not set; refused by name when sent.</summary>
        public bool? IsRestreamer { get; init; }

        /// <summary>An STB lock the reseller may not set; refused by name when sent.</summary>
        public bool? IsStbLock { get; init; }

        /// <summary>A country lock the reseller may not set; refused by name when sent.</summary>
        public bool? IsCountryLock { get; init; }

        /// <summary>A trial flag the reseller may not set; refused by name when sent.</summary>
        public bool? IsTrial { get; init; }

        /// <summary>An ISP lock the reseller may not set; refused by name when sent.</summary>
        public bool? IsIspLock { get; init; }

        /// <summary>An issuer the reseller may not set; refused by name when sent.</summary>
        public string? ResellerId { get; init; }

        /// <summary>An owner id the reseller may not set; refused by name when sent.</summary>
        public string? OwnerId { get; init; }

        /// <summary>An owner name the reseller may not set; refused by name when sent.</summary>
        public string? OwnerUsername { get; init; }
    }
}
