namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// The wire shape of <c>GET /player_api/{playlist-id}</c>: the installation's server facts
    /// and the subscription's public facts.
    /// </summary>
    public sealed record PlayerApiBaseInfo
    {
        /// <summary>The main server and settings facts exposed to players.</summary>
        public required PlayerApiServerInfo Server { get; init; }

        /// <summary>The subscription facts exposed to players.</summary>
        public required PlayerApiSubscriptionInfo Subscription { get; init; }
    }
}
