namespace Fluxy.Core.Subscriptions.Utils
{
    /// <summary>
    /// How many rows each of the reseller dashboard's two preview lists holds.
    /// </summary>
    /// <remarks>
    /// The limits live in this layer rather than in the transport so the service can cut both
    /// lists without referencing the API assembly. Each list previews a surface that has its own
    /// paged endpoint, so the numbers are deliberately small.
    /// </remarks>
    public static class ResellerDashboardLimits
    {
        /// <summary>How many of the reseller's latest log entries the activity list shows.</summary>
        public const int ActivityPageSize = 8;

        /// <summary>How many of the reseller's active subscriptions the expiry list shows.</summary>
        public const int SubscriptionPageSize = 8;
    }
}
