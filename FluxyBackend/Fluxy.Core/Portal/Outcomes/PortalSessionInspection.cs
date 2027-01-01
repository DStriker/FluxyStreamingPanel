namespace Fluxy.Core.Portal.Outcomes
{
    /// <summary>
    /// Read-only classification of a MAC's portal session used by the public guard.
    /// </summary>
    /// <param name="State">Classified session state.</param>
    /// <param name="BoundDeviceHash">SHA-256 hash bound to a profiled session, or null.</param>
    /// <param name="SubscriptionId">Subscription identifier the session is bound to, or null.</param>
    public sealed record PortalSessionInspection(
        Enums.PortalSessionState State,
        string? BoundDeviceHash,
        Guid? SubscriptionId = null);
}
