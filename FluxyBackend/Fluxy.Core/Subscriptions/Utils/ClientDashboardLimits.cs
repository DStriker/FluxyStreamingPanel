namespace Fluxy.Core.Subscriptions.Utils
{
    /// <summary>
    /// How many rows each of the client dashboard's two preview lists holds.
    /// </summary>
    /// <remarks>
    /// The limits live in Core rather than in the transport so the service cuts both lists
    /// without naming the API assembly. Each list previews a surface that has its own paged
    /// endpoint, so the numbers are deliberately small.
    /// </remarks>
    public static class ClientDashboardLimits
    {
        /// <summary>How many usable subscriptions the dashboard preview shows.</summary>
        public const int SubscriptionPageSize = 8;

        /// <summary>How many of the caller's newest connections the dashboard preview shows.</summary>
        public const int RecentConnectionLimit = 5;
    }
}
