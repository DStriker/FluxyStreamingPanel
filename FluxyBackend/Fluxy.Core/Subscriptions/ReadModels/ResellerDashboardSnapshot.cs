namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// Everything the reseller dashboard draws in one answer: the balance, the live and issued
    /// figures, and the two short lists beneath them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One read for one screen.</b> The four counters come from four different sources - the
    /// connection log, the subscriptions, the account row and the user log - and shipping them
    /// together is what keeps a dashboard that refreshes from opening four requests that could
    /// answer from four different moments.
    /// </para>
    /// <para>
    /// <see cref="Activity"/> and <see cref="Subscriptions"/> are deliberately short: both lists
    /// are a preview of a surface that has its own paged endpoint, and the limits they are cut at
    /// live in <c>ResellerDashboardLimits</c>.
    /// </para>
    /// </remarks>
    public sealed record ResellerDashboardSnapshot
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
        public required IReadOnlyList<ResellerDashboardActivityItem> Activity { get; init; }

        /// <summary>The reseller's active subscriptions that expire soonest, soonest first.</summary>
        public required IReadOnlyList<ResellerDashboardSubscriptionItem> Subscriptions { get; init; }
    }
}
