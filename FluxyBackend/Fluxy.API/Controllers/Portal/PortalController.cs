using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Models;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fluxy.API.Controllers.Portal
{
    /// <summary>
    /// The public Stalker portal endpoint rooted at <c>/portal</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Anonymous, GET-only and guarded through <see cref="PublicApiEndpointAttribute"/> with the
    /// appended <see cref="PublicApiAccessKind.Portal"/> kind. P0 guard refusals answer the
    /// neutral <c>404 portal_not_found</c> JSON envelope from the middleware; endpoint-level
    /// auth/policy failures answer the fixed <c>200 text/plain</c> Stalker sentences and every
    /// success is the <c>{"js": ...}</c> JSON envelope. Every response is no-store.
    /// </para>
    /// <para>
    /// The controller reads query/cookie/Bearer facts manually, assembles the Core request and
    /// maps the service outcome to HTTP. It carries no CSRF pair and no authenticated policy.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("portal")]
    [PublicApiEndpoint(
        PublicApiAccessKind.Portal,
        PortalLimits.NotFoundCode,
        PortalLimits.NotFoundMessage)]
    public sealed class PortalController : ControllerBase
    {
        /// <summary>Media type of every successful portal JSON answer.</summary>
        public const string JsonMediaType = "application/json; charset=utf-8";

        /// <summary>Media type of the two fixed text failure answers.</summary>
        public const string TextMediaType = "text/plain; charset=utf-8";

        private readonly IPortalService _portal;
        private readonly IOptions<PublicApiOptions> _publicApiOptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="PortalController"/> class.
        /// </summary>
        /// <param name="portal">Portal protocol service.</param>
        /// <param name="publicApiOptions">Trusted-proxy options for the socket-address fallback.</param>
        public PortalController(
            IPortalService portal,
            IOptions<PublicApiOptions> publicApiOptions)
        {
            _portal = portal;
            _publicApiOptions = publicApiOptions;
        }

        /// <summary>Handles one Stalker portal request.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        [HttpGet]
        public async Task<IActionResult> Handle(CancellationToken cancellationToken)
        {
            var result = await _portal.HandleAsync(BuildRequest(), cancellationToken);

            Response.Headers.CacheControl = "no-store";

            return result.Kind switch
            {
                PortalResponseKind.Json => new ContentResult
                {
                    Content = result.Json,
                    ContentType = JsonMediaType,
                    StatusCode = StatusCodes.Status200OK
                },
                PortalResponseKind.AuthorizationFailed => new ContentResult
                {
                    Content = PortalLimits.AuthorizationFailedText,
                    ContentType = TextMediaType,
                    StatusCode = StatusCodes.Status200OK
                },
                PortalResponseKind.AccessDenied => new ContentResult
                {
                    Content = PortalLimits.AccessDeniedText,
                    ContentType = TextMediaType,
                    StatusCode = StatusCodes.Status200OK
                },
                _ => ApiResults.NotFound(PortalLimits.NotFoundCode, PortalLimits.NotFoundMessage)
            };
        }

        private PortalRequest BuildRequest()
        {
            var query = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            foreach (var pair in Request.Query)
            {
                query[pair.Key] = pair.Value.Count > 0 ? pair.Value[0] : null;
            }

            var decision = PublicApiGuardItems.DecisionOf(HttpContext);
            var clientAddress = decision?.ClientAddress
                ?? PublicApiClientAddress.Resolve(
                    HttpContext.Connection.RemoteIpAddress?.ToString(),
                    Request.Headers["X-Forwarded-For"].ToString(),
                    _publicApiOptions.Value.TrustedProxies);

            return new PortalRequest
            {
                Query = query,
                Type = QueryValue(query, "type")?.Trim().ToLowerInvariant(),
                Action = QueryValue(query, "action")?.Trim().ToLowerInvariant(),
                Mac = QueryValue(query, "mac") ?? Cookie("mac"),
                Token = ReadBearer() ?? Cookie("token") ?? Cookie("access_token"),
                DeviceId = DeviceIdentity(query),
                ClientAddress = clientAddress,
                RemoteAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Host = Request.Host.Value,
                Scheme = Request.Scheme,
                ForwardedHost = Request.Headers["X-Forwarded-Host"].ToString(),
                ForwardedProto = Request.Headers["X-Forwarded-Proto"].ToString(),
                UserAgent = Request.Headers.UserAgent.FirstOrDefault()
            };
        }

        private string? ReadBearer()
        {
            var header = Request.Headers.Authorization.ToString().Trim();
            const string Scheme = "Bearer ";

            if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var token = header[Scheme.Length..].Trim();

            return string.IsNullOrEmpty(token) ? null : token;
        }

        private string? Cookie(string name)
        {
            var value = Request.Cookies[name]?.Trim();

            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static string? QueryValue(
            IReadOnlyDictionary<string, string?> query,
            string name)
        {
            if (query.TryGetValue(name, out var value))
            {
                return value;
            }

            foreach (var pair in query)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }

            return null;
        }

        private static string? DeviceIdentity(IReadOnlyDictionary<string, string?> query)
        {
            var deviceId = QueryValue(query, "device_id")?.Trim();

            if (!string.IsNullOrEmpty(deviceId))
            {
                return deviceId;
            }

            var serial = QueryValue(query, "sn")?.Trim();

            return string.IsNullOrEmpty(serial) ? null : serial;
        }
    }
}
