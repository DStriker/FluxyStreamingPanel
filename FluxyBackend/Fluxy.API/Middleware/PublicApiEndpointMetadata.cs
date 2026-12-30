using Fluxy.Core.PublicAccess.Enums;

namespace Fluxy.API.Middleware
{
    /// <summary>
    /// The neutral refusal metadata a public endpoint declares for the shared guard.
    /// </summary>
    /// <remarks>
    /// Every public prefix endpoint declares an access kind and the one refusal code/message
    /// every guard rule answers with. The middleware maps any refused decision to that body with
    /// HTTP 404 and <c>Cache-Control: no-store</c>; it never distinguishes why the request was
    /// refused.
    /// </remarks>
    public sealed record PublicApiEndpointMetadata
    {
        /// <summary>Which access credential the endpoint resolves a subscription from.</summary>
        public required PublicApiAccessKind AccessKind { get; init; }

        /// <summary>The opaque refusal code of this endpoint.</summary>
        public required string RefusalCode { get; init; }

        /// <summary>The neutral refusal sentence of this endpoint.</summary>
        public required string RefusalMessage { get; init; }

        /// <summary>
        /// Whether the endpoint admits a known subscription whose status is Expired or Blocked.
        /// Defaults to false so every P0 endpoint keeps the normal status gate.
        /// </summary>
        public bool AllowInactiveSubscription { get; init; }
    }
}
