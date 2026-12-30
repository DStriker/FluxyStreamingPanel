namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// One row of the reseller subscriptions table: the admin row minus the creator, plus the
    /// plan's price for the prolongation confirmation.
    /// </summary>
    /// <remarks>
    /// <b>No creator column.</b> Every row is the caller's own, so an issuer column would name the
    /// same account in every row and leak nothing; it is dropped because the screen has no issuer
    /// filter and no use for it. The owner stays, because the reseller sells to itself and to
    /// clients and the table draws whose subscription each row is.
    /// </remarks>
    public sealed record ResellerSubscriptionItemResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Identifier of the owner, as text.</summary>
        public required string UserId { get; init; }

        /// <summary>Login name of the owner.</summary>
        public required string Username { get; init; }

        /// <summary>Whether the owner's effective status is Blocked.</summary>
        public required bool OwnerBlocked { get; init; }

        /// <summary>Identifier of the tariff plan, as text, or null.</summary>
        public string? TariffPlanId { get; init; }

        /// <summary>Name of that plan, or null.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>How many units of the plan's duration it lasts for, or null when there is no plan.</summary>
        public int? TariffPlanDurationValue { get; init; }

        /// <summary>Unit of that length, or null when there is no plan.</summary>
        public string? TariffPlanDurationUnit { get; init; }

        /// <summary>Price of one period of the plan in credits, or null when there is no plan.</summary>
        public int? TariffPlanCost { get; init; }

        /// <summary>When the subscription was issued.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Whether the subscription counts as a trial - the plan's answer when one is attached.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>The computed state, as the name of the enum member.</summary>
        public required string Status { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>How many connections are running right now.</summary>
        public int ActiveConnectionCount { get; init; }

        /// <summary>The playlist service's identifier, or null.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>The MAG device's MAC, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>The Enigma2 device's MAC, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Whether the effective plan allows a playlist.</summary>
        public required bool SupportsPlaylist { get; init; }

        /// <summary>Whether the effective plan allows a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the effective plan allows an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>Effective output formats as enum member names: <c>mpegTs</c>, <c>hls</c>.</summary>
        public required IReadOnlyList<string> OutputFormats { get; init; }
    }

    /// <summary>One page of the reseller subscriptions table, with the count the pager is built from.</summary>
    public sealed record ResellerSubscriptionPageResponse
    {
        /// <summary>The subscriptions this page holds, in the requested order.</summary>
        public required IReadOnlyList<ResellerSubscriptionItemResponse> Items { get; init; }

        /// <summary>How many subscriptions the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many subscriptions one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
