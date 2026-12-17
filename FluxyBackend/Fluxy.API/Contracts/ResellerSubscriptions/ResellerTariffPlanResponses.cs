namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// One tariff plan as a reseller reads it: every setting the plan carries, with cost, and
    /// without the relation identifiers the read-only screen never draws.
    /// </summary>
    /// <remarks>
    /// The reseller plan read is read-only and answers the plans available to the caller's own
    /// group (or a resolved owner's). It carries every setting and the cost, because the form's
    /// read-only plan summary draws the duration, the cost, the services, the formats and the
    /// connection ceiling; the two relation counts are carried the way the admin row carries
    /// them, and the bouquet names so the table can list them rather than their count.
    /// </remarks>
    public sealed record ResellerTariffPlanResponse
    {
        /// <summary>Identifier of the plan, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Whether the plan is a free trial.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>Cost in credits.</summary>
        public required int Cost { get; init; }

        /// <summary>How much of the validity period the plan lasts for.</summary>
        public required int DurationValue { get; init; }

        /// <summary>Unit of the validity period: hours, days, months or years.</summary>
        public required string DurationUnit { get; init; }

        /// <summary>Whether the plan may be delivered as an M3U playlist.</summary>
        public required bool SupportsM3u { get; init; }

        /// <summary>Whether the plan may be delivered to a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the plan may be delivered to an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>Whether the plan may be delivered as an MPEG-TS stream.</summary>
        public required bool OutputMpegTs { get; init; }

        /// <summary>Whether the plan may be delivered as an HLS stream.</summary>
        public required bool OutputHls { get; init; }

        /// <summary>Whether a MAG device's STB identifier is checked strictly.</summary>
        public required bool StrictStbDeviceId { get; init; }

        /// <summary>Whether a subscriber may restream.</summary>
        public required bool AllowRestream { get; init; }

        /// <summary>How many devices may be connected at the same time.</summary>
        public required int MaxConnections { get; init; }

        /// <summary>Whether connections from different countries are allowed at the same time.</summary>
        public required bool AllowMultipleCountries { get; init; }

        /// <summary>How many user groups may be sold the plan.</summary>
        public required int UserGroupCount { get; init; }

        /// <summary>How many bouquets the plan delivers.</summary>
        public required int BouquetCount { get; init; }

        /// <summary>The names of the bouquets the plan delivers, in the bouquets' own order.</summary>
        public required IReadOnlyList<string> BouquetNames { get; init; }
    }

    /// <summary>One page of the reseller plan table, with the count the pager is built from.</summary>
    public sealed record ResellerTariffPlanPageResponse
    {
        /// <summary>The plans this page holds, in the requested order.</summary>
        public required IReadOnlyList<ResellerTariffPlanResponse> Items { get; init; }

        /// <summary>How many plans the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many plans one page holds.</summary>
        public required int PageSize { get; init; }
    }

    /// <summary>One plan in full, for the reseller form's read-only summary.</summary>
    public sealed record ResellerTariffPlanDetailResponse
    {
        /// <summary>Identifier of the plan, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Whether the plan is a free trial.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>Cost in credits.</summary>
        public required int Cost { get; init; }

        /// <summary>How much of the validity period the plan lasts for.</summary>
        public required int DurationValue { get; init; }

        /// <summary>Unit of the validity period: hours, days, months or years.</summary>
        public required string DurationUnit { get; init; }

        /// <summary>Whether the plan may be delivered as an M3U playlist.</summary>
        public required bool SupportsM3u { get; init; }

        /// <summary>Whether the plan may be delivered to a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the plan may be delivered to an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>Whether the plan may be delivered as an MPEG-TS stream.</summary>
        public required bool OutputMpegTs { get; init; }

        /// <summary>Whether the plan may be delivered as an HLS stream.</summary>
        public required bool OutputHls { get; init; }

        /// <summary>Whether a MAG device's STB identifier is checked strictly.</summary>
        public required bool StrictStbDeviceId { get; init; }

        /// <summary>Whether a subscriber may restream.</summary>
        public required bool AllowRestream { get; init; }

        /// <summary>How many devices may be connected at the same time.</summary>
        public required int MaxConnections { get; init; }

        /// <summary>Whether connections from different countries are allowed at the same time.</summary>
        public required bool AllowMultipleCountries { get; init; }

        /// <summary>Every group that may be sold the plan, as text.</summary>
        public required IReadOnlyList<string> UserGroupIds { get; init; }

        /// <summary>Every bouquet the plan delivers, as text.</summary>
        public required IReadOnlyList<string> BouquetIds { get; init; }

        /// <summary>The names of every bouquet the plan delivers, in the same order as the ids.</summary>
        public required IReadOnlyList<string> BouquetNames { get; init; }
    }
}
