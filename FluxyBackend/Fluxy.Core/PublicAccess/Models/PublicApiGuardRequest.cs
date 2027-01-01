using Fluxy.Core.PublicAccess.Enums;

namespace Fluxy.Core.PublicAccess.Models
{
    /// <summary>
    /// The facts the shared public-API guard evaluates for one incoming request.
    /// </summary>
    /// <remarks>
    /// The request is assembled by the HTTP middleware from the endpoint metadata, the route,
    /// the query string, the socket address and the headers. Core knows nothing about HTTP: the
    /// guard receives plain strings and evaluates the fixed order of rules against them.
    /// </remarks>
    public sealed record PublicApiGuardRequest
    {
        /// <summary>Which access credential the endpoint resolves a subscription from.</summary>
        public required PublicApiAccessKind AccessKind { get; init; }

        /// <summary>Playlist identifier named by the request, or null.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>MAG MAC named by the request, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>Play token named by the request, or null.</summary>
        public string? PlayToken { get; init; }

        /// <summary>Address of the immediate socket peer, or null when the host did not expose one.</summary>
        public string? RemoteAddress { get; init; }

        /// <summary>Raw <c>X-Forwarded-For</c> header value, or null when absent.</summary>
        public string? ForwardedFor { get; init; }

        /// <summary>Whole submitted <c>User-Agent</c> header, or null when absent.</summary>
        public string? UserAgent { get; init; }

        /// <summary>
        /// Whether the endpoint admits a known subscription whose status is Expired or Blocked.
        /// Defaults to false so every P0 call site keeps the normal status gate.
        /// </summary>
        public bool AllowInactiveSubscription { get; init; }

        /// <summary>Portal-only: query <c>type</c> lower-cased, or null.</summary>
        public string? PortalType { get; init; }

        /// <summary>Portal-only: query <c>action</c> lower-cased, or null.</summary>
        public string? PortalAction { get; init; }

        /// <summary>Portal-only: query <c>device_id</c> trimmed, else <c>sn</c> trimmed, or null.</summary>
        public string? PortalDeviceId { get; init; }
    }
}
