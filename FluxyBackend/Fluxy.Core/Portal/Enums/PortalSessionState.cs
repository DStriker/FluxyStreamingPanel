namespace Fluxy.Core.Portal.Enums
{
    /// <summary>
    /// The outcome of one portal session-store operation.
    /// </summary>
    /// <remarks>
    /// The state machine distinguishes a missing or mismatched session from an annulled pending
    /// token and from an unavailable Redis: the endpoint maps every authentication-shaped failure to
    /// the same generic answer, but the guard classification treats an unavailable store as
    /// not-suspicious so a Redis outage does not look like an attack.
    /// </remarks>
    public enum PortalSessionState
    {
        /// <summary>No session key exists for the MAC.</summary>
        Missing = 0,

        /// <summary>A session exists but the presented token hash does not match.</summary>
        InvalidHash = 1,

        /// <summary>A pending session whose next allowed action is <c>get_profile</c>.</summary>
        PendingForProfile = 2,

        /// <summary>A pending session presented for an action other than <c>get_profile</c>.</summary>
        PendingWrongAction = 3,

        /// <summary>The session has completed <c>get_profile</c> and is fully profiled.</summary>
        Profiled = 4,

        /// <summary>The pending session was annulled by misuse.</summary>
        Annulled = 5,

        /// <summary>The pending session was activated into a profiled session.</summary>
        Activated = 6,

        /// <summary>Redis is unavailable or the operation failed; callers fail closed.</summary>
        Unavailable = 7
    }
}
