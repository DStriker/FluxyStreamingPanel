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
        /// P0 but deliberately not enforced until P4.
        /// </summary>
        public bool? EffectiveStbLock { get; init; }

        /// <summary>The outcome for a resolved subscription that passed.</summary>
        public static PublicApiAccessOutcome Permit(Guid subscriptionId, bool effectiveStbLock)
            => new()
            {
                Allowed = true,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock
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
