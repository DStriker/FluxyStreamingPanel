namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// The stored subscription facts and attached-plan facts the public guard resolves one
    /// subscription from.
    /// </summary>
    /// <remarks>
    /// Only the projection's fields are read here. Plan facts are nullable: a null pair means no
    /// tariff plan is attached and the stored subscription flags are the effective ones.
    /// </remarks>
    public sealed record SubscriptionPublicAccessRow
    {
        /// <summary>Identifier of the resolved subscription.</summary>
        public required Guid Id { get; init; }

        /// <summary>Moment the subscription lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Whether the owner's effective status, or its group's, is Blocked.</summary>
        public required bool OwnerBlocked { get; init; }

        /// <summary>Whether the subscription counts as a trial, plan-derived value first.</summary>
        public required bool EffectiveTrial { get; init; }

        /// <summary>Addresses the subscription may be watched from; empty means unrestricted.</summary>
        public required IReadOnlyList<string> IpWhitelist { get; init; }

        /// <summary>User agents it may be watched with; empty means unrestricted.</summary>
        public required IReadOnlyList<string> UserAgentWhitelist { get; init; }

        /// <summary>Stored provider-lock flag.</summary>
        public required bool IsIspLock { get; init; }

        /// <summary>Stored country-lock flag.</summary>
        public required bool IsCountryLock { get; init; }

        /// <summary>Stored STB-lock flag.</summary>
        public required bool IsStbLock { get; init; }

        /// <summary>Pinned country code, or null when none is pinned.</summary>
        public string? PinnedCountryCode { get; init; }

        /// <summary>Pinned provider name, or null when none is pinned.</summary>
        public string? PinnedIsp { get; init; }

        /// <summary>Whether a tariff plan is attached to the subscription.</summary>
        public required bool HasPlan { get; init; }

        /// <summary>Plan fact: whether multiple countries are allowed, or null with no plan.</summary>
        public bool? AllowMultipleCountries { get; init; }

        /// <summary>Plan fact: whether the MAG STB device id is checked strictly, or null with no plan.</summary>
        public bool? StrictStbDeviceId { get; init; }

        /// <summary>Stored configured STB device identifier, or null.</summary>
        public string? StbDeviceId { get; init; }
    }
}
