using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.PublicAccess.Outcomes
{
    /// <summary>
    /// The guard's verdict for one public-API request.
    /// </summary>
    /// <remarks>
    /// <see cref="Reason"/> is the single failure reason to record when the request is refused;
    /// it is null when the request is allowed. The HTTP middleware never turns the reason into a
    /// different response shape: every refusal is the endpoint's neutral 404 envelope.
    /// </remarks>
    public sealed record PublicApiGuardDecision
    {
        /// <summary>Whether the request may proceed to its endpoint.</summary>
        public required bool Allowed { get; init; }

        /// <summary>Why the request was refused, or null when it was allowed.</summary>
        public ApiRequestFailureReason? Reason { get; init; }

        /// <summary>Identifier of the resolved subscription, when the endpoint resolved one.</summary>
        public Guid? SubscriptionId { get; init; }

        /// <summary>
        /// Effective STB lock value recorded for the resolved subscription. P0 never enforces
        /// it; P4 owns the MAG STB device identifier and its enforcement.
        /// </summary>
        public bool? EffectiveStbLock { get; init; }

        /// <summary>
        /// Resolved client address the guard attributed the request to (trusted-proxy aware), or
        /// null when the request never reached access resolution.
        /// </summary>
        public string? ClientAddress { get; init; }

        /// <summary>The decision for a request that passed every rule.</summary>
        /// <param name="subscriptionId">Resolved subscription identifier, when any.</param>
        /// <param name="effectiveStbLock">Effective STB lock recorded for diagnostics.</param>
        /// <param name="clientAddress">Resolved client address the request was attributed to.</param>
        public static PublicApiGuardDecision Permit(
            Guid? subscriptionId = null,
            bool? effectiveStbLock = null,
            string? clientAddress = null)
            => new()
            {
                Allowed = true,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock,
                ClientAddress = clientAddress
            };

        /// <summary>The decision for a refused request.</summary>
        /// <param name="reason">Single failure reason to record.</param>
        /// <param name="subscriptionId">Resolved subscription identifier, when any.</param>
        /// <param name="effectiveStbLock">Effective STB lock recorded for diagnostics.</param>
        /// <param name="clientAddress">Resolved client address the request was attributed to.</param>
        public static PublicApiGuardDecision Refuse(
            ApiRequestFailureReason reason,
            Guid? subscriptionId = null,
            bool? effectiveStbLock = null,
            string? clientAddress = null)
            => new()
            {
                Allowed = false,
                Reason = reason,
                SubscriptionId = subscriptionId,
                EffectiveStbLock = effectiveStbLock,
                ClientAddress = clientAddress
            };
    }
}
