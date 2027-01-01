using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.PublicAccess.Outcomes
{
    /// <summary>
    /// The outcome of resolving a public subscription and evaluating its status and restrictions.
    /// </summary>
    /// <remarks>
    /// <see cref="IsInvalidIncomplete"/> separates a malformed/unknown/missing access identifier
    /// (which opens or advances the suspicious throttle window) from a valid-identity denial such
    /// as an expired subscription or a subscription restriction (which never opens a window).
    /// </remarks>
    public sealed record PublicApiAccessOutcome
    {
        /// <summary>Whether the subscription passed status and every restriction.</summary>
        public required bool Allowed { get; init; }

        /// <summary>Why the subscription was refused, or null when allowed.</summary>
        public ApiRequestFailureReason? Reason { get; init; }

        /// <summary>
        /// Whether the refusal is an invalid or incomplete request (unknown identifier or missing
        /// access parameters) rather than a valid-identity denial.
        /// </summary>
        public bool IsInvalidIncomplete { get; init; }

        /// <summary>Identifier of the resolved subscription, when one was resolved.</summary>
        public Guid? SubscriptionId { get; init; }

        /// <summary>
        /// Effective STB lock computed from the attached plan or the stored flag. Recorded in
        /// P0 and enforced by the portal endpoint (P4).
        /// </summary>
        public bool? EffectiveStbLock { get; init; }

        /// <summary>
        /// Portal-only: the guard classification found the request suspicious and the throttle
        /// should open or advance the suspicious window. Defaults to false so every existing
        /// access kind keeps its previous throttle behaviour.
        /// </summary>
        public bool OpenSuspiciousWindow { get; init; }

        /// <summary>
        /// The outcome for a resolved subscription that passed.
        /// </summary>
        /// <param name="subscriptionId">Resolved subscription identifier.</param>
        /// <param name="effectiveStbLock">Effective STB lock.</param>
        /// <param name="openSuspiciousWindow">Whether the guard should open/advance the window.</param>
        public static PublicApiAccessOutcome Permit(
            Guid subscriptionId,
            bool effectiveStbLock,
            bool openSuspiciousWindow = false)
            => new()
            {
                Allowed = true,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock,
                OpenSuspiciousWindow = openSuspiciousWindow
            };

        /// <summary>
        /// The outcome for an admitted Portal request whose suspiciousness was classified
        /// without denying: the portal endpoint shapes its own Stalker response.
        /// </summary>
        /// <param name="openSuspiciousWindow">Whether the guard should open/advance the window.</param>
        /// <param name="subscriptionId">Resolved subscription identifier, or null.</param>
        /// <param name="effectiveStbLock">Effective STB lock, or null.</param>
        public static PublicApiAccessOutcome Portal(
            bool openSuspiciousWindow,
            Guid? subscriptionId = null,
            bool? effectiveStbLock = null)
            => new()
            {
                Allowed = true,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock,
                OpenSuspiciousWindow = openSuspiciousWindow
            };

        /// <summary>The outcome for a request the endpoint requires no identity for.</summary>
        public static PublicApiAccessOutcome NoIdentity()
            => new() { Allowed = true };

        /// <summary>The outcome for a malformed, unknown or missing access identifier.</summary>
        public static PublicApiAccessOutcome Invalid(ApiRequestFailureReason reason)
            => new()
            {
                Allowed = false,
                Reason = reason,
                IsInvalidIncomplete = true
            };

        /// <summary>The outcome for a valid subscription denied by status or a restriction.</summary>
        public static PublicApiAccessOutcome Denied(
            ApiRequestFailureReason reason,
            Guid subscriptionId,
            bool effectiveStbLock)
            => new()
            {
                Allowed = false,
                Reason = reason,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock
            };
    }
}
