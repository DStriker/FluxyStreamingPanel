namespace Fluxy.Core.Portal.Outcomes
{
    /// <summary>
    /// Answer of a state-changing portal session-store operation.
    /// </summary>
    /// <param name="State">Resulting session state.</param>
    /// <param name="BoundDeviceHash">Device hash bound to the session, when known.</param>
    /// <param name="SubscriptionId">Subscription identifier the session is bound to, when known.</param>
    public sealed record PortalSessionResult(
        Enums.PortalSessionState State,
        string? BoundDeviceHash,
        Guid? SubscriptionId = null);
}
