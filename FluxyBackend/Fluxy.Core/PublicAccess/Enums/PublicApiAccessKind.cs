namespace Fluxy.Core.PublicAccess.Enums
{
    /// <summary>
    /// Which access credential a public endpoint resolves a subscription from.
    /// </summary>
    /// <remarks>
    /// Every public controller carries this in its endpoint metadata so the shared guard knows
    /// what to parse before the action runs. <see cref="None"/> means the endpoint is public but
    /// carries no subscription identity (a status probe or a static public surface); the guard
    /// still applies the blacklist, user-agent and throttle checks.
    /// </remarks>
    public enum PublicApiAccessKind
    {
        /// <summary>The endpoint needs no subscription identity.</summary>
        None = 0,

        /// <summary>The request names a playlist identifier.</summary>
        PlaylistId = 1,

        /// <summary>The request names a MAG MAC address.</summary>
        Mac = 2,

        /// <summary>The request names a play token.</summary>
        PlayToken = 3,

        /// <summary>
        /// The request names either a playlist identifier (32 lower-case hex digits) or a MAG MAC
        /// address accompanied by a <c>play_token</c> query value.
        /// </summary>
        PlaylistIdOrMac = 4,

        /// <summary>
        /// The Stalker portal protocol endpoint (<c>/portal</c>): MAC, portal token, request
        /// type/action and optional device identity classified by the guard, with the endpoint
        /// shaping its own Stalker responses.
        /// </summary>
        Portal = 5
    }
}
