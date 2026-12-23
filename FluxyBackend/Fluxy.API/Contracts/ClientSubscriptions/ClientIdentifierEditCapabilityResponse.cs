namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// Whether one service identifier may be replaced by the client, and the server reason.
    /// </summary>
    public sealed record ClientIdentifierEditCapabilityResponse
    {
        /// <summary>True only when the service is present, a plan is attached and it supports the service.</summary>
        public required bool Editable { get; init; }

        /// <summary>One of editable, service_absent, plan_missing, plan_not_supported.</summary>
        public required string Reason { get; init; }
    }
}
