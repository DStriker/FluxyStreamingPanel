namespace Fluxy.API.Contracts.ResellerDashboard
{
    /// <summary>
    /// The reseller dashboard: the balance, the live and issued figures, and the two short lists
    /// beneath them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A rename of the Core snapshot rather than a second opinion: every field below answers one
    /// member of <c>ResellerDashboardSnapshot</c>, and <c>generatedAt</c> is when the snapshot was
    /// assembled - not when the answer reached the wire.
    /// </para>
    /// <para>
    /// <b>One read for one screen.</b> The four counters come from four different sources, and
    /// shipping them together is what keeps a dashboard that refreshes from opening four requests
    /// that could answer from four different moments. The two lists are previews of surfaces that
    /// have their own paged endpoints, so both are short and their length is the server's decision.
    /// </para>
    /// </remarks>
    public sealed record ResellerDashboardResponse
    {
        /// <summary>Moment the snapshot was assembled.</summary>
        public required DateTimeOffset GeneratedAt { get; init; }

        /// <summary>Credit balance of the reseller's account.</summary>
        public required int Credits { get; init; }

        /// <summary>How many connections of this reseller's subscriptions are running right now.</summary>
        public required int ActiveConnections { get; init; }

        /// <summary>
        /// How many distinct accounts own at least one of those running connections - one viewer
        /// with two connections counts once.
        /// </summary>
        public required int UsersWithActiveConnections { get; init; }

        /// <summary>How many of the reseller's subscriptions are active right now.</summary>
        public required int ActiveSubscriptions { get; init; }

        /// <summary>The latest events about the reseller's account, newest first.</summary>
        public required IReadOnlyList<ResellerDashboardActivityResponse> Activity { get; init; }

        /// <summary>The reseller's active subscriptions, soonest expiry first.</summary>
        public required IReadOnlyList<ResellerDashboardSubscriptionResponse> Subscriptions { get; init; }
    }
}
