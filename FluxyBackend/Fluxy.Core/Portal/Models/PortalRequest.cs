namespace Fluxy.Core.Portal.Models
{
    /// <summary>
    /// One portal request as the endpoint hands it to the portal service.
    /// </summary>
    /// <remarks>
    /// The controller assembles the request from the query string, cookies, the Bearer header and
    /// the guard's resolved client address. Everything the action handlers need - including the
    /// raw query map used by <c>create_link</c> and the watchdog - travels here so the service does
    /// not depend on ASP.NET.
    /// </remarks>
    public sealed record PortalRequest
    {
        /// <summary>All query parameters of the request, first value per name.</summary>
        public required IReadOnlyDictionary<string, string?> Query { get; init; }

        /// <summary>Requested <c>type</c>, lower-case, or null.</summary>
        public string? Type { get; init; }

        /// <summary>Requested <c>action</c>, lower-case, or null.</summary>
        public string? Action { get; init; }

        /// <summary>MAC supplied by query <c>mac</c> or cookie <c>mac</c>, or null.</summary>
        public string? Mac { get; init; }

        /// <summary>Portal token from the Bearer header or the <c>token</c>/<c>access_token</c> cookies, or null.</summary>
        public string? Token { get; init; }

        /// <summary>Presented device identity: trimmed <c>device_id</c>, else trimmed <c>sn</c>, or null.</summary>
        public string? DeviceId { get; init; }

        /// <summary>Guard-resolved client address the request is attributed to.</summary>
        public required string ClientAddress { get; init; }

        /// <summary>Immediate socket peer address, or null, used by trusted-proxy URL authority.</summary>
        public string? RemoteAddress { get; init; }

        /// <summary>Request <c>Host</c> header value, or null.</summary>
        public string? Host { get; init; }

        /// <summary>Request scheme, or null.</summary>
        public string? Scheme { get; init; }

        /// <summary>Raw <c>X-Forwarded-Host</c> header, or null.</summary>
        public string? ForwardedHost { get; init; }

        /// <summary>Raw <c>X-Forwarded-Proto</c> header, or null.</summary>
        public string? ForwardedProto { get; init; }

        /// <summary>Raw <c>User-Agent</c> header, or null.</summary>
        public string? UserAgent { get; init; }
    }
}
