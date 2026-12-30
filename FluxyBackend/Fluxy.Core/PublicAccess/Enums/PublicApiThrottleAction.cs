namespace Fluxy.Core.PublicAccess.Enums
{
    /// <summary>
    /// The throttle service's verdict for one public-API request.
    /// </summary>
    public enum PublicApiThrottleAction
    {
        /// <summary>The request may proceed (or its own non-throttle refusal stands).</summary>
        Allowed = 0,

        /// <summary>The limit was exceeded; a ban was ensured and the request is refused.</summary>
        RateLimited = 1,

        /// <summary>The window store was unavailable; fail closed as a rate-limited refusal.</summary>
        StoreUnavailable = 2
    }
}
