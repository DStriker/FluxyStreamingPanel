using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// Whether one service identifier may be replaced by the client, and why not when it may not.
    /// </summary>
    public sealed record ClientIdentifierEditCapability
    {
        /// <summary>True only when the service is present, a plan is attached and the plan supports it.</summary>
        public required bool Editable { get; init; }

        /// <summary>Server-authoritative reason for the answer.</summary>
        public required ClientIdentifierEditReason Reason { get; init; }
    }
}
