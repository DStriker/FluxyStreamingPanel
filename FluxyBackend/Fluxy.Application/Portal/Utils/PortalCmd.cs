using System.Net;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Core.Servers.Models;
using Fluxy.Core.Servers.Utils;

namespace Fluxy.Application.Portal.Utils
{
    /// <summary>
    /// Validation of the <c>cmd</c> value a portal <c>create_link</c> request carries.
    /// </summary>
    /// <remarks>
    /// The command is validated by shape only and never fetched. It must be an absolute
    /// <c>http</c>/<c>https</c> URL with no userinfo, query or fragment whose path is exactly the
    /// one segment shape the requested family owns (<c>/ch/{guid}</c>, <c>/vod/{guid}</c> or
    /// <c>/episode/{guid}</c>) and whose host is local (localhost, a loopback address, the current
    /// request's own host, or the main server).
    /// </remarks>
    public static class PortalCmd
    {
        /// <summary>
        /// Parses and validates a local <c>cmd</c> for the requested portal type.
        /// </summary>
        /// <param name="cmd">Raw decoded <c>cmd</c> query value, possibly null.</param>
        /// <param name="requestType">Requested portal type (<c>itv</c>, <c>vod</c> or <c>series</c>).</param>
        /// <param name="targetId">Parsed target identifier when valid.</param>
        /// <returns>True only when the URL has the exact local shape for that type.</returns>
        public static bool TryParseTarget(string? cmd, string? requestType, out Guid targetId)
        {
            targetId = Guid.Empty;

            if (string.IsNullOrWhiteSpace(cmd) || requestType is null)
            {
                return false;
            }

            var raw = cmd.Trim();

            if (raw.Contains('?', StringComparison.Ordinal)
                || raw.Contains('#', StringComparison.Ordinal))
            {
                return false;
            }

            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment))
            {
                return false;
            }

            var expectedSegment = requestType switch
            {
                "itv" => "ch",
                "vod" => "vod",
                "series" => "episode",
                _ => null
            };

            if (expectedSegment is null)
            {
                return false;
            }

            var path = uri.AbsolutePath;

            if (!path.StartsWith('/') || path.EndsWith('/'))
            {
                return false;
            }

            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length != 2
                || !string.Equals(segments[0], expectedSegment, StringComparison.Ordinal))
            {
                return false;
            }

            return Guid.TryParse(segments[1], out targetId);
        }

        /// <summary>
        /// Whether the parsed command's host is one of the allowed local hosts.
        /// </summary>
        /// <param name="cmd">Raw command value already validated by <see cref="TryParseTarget"/>.</param>
        /// <param name="requestHost">Current request's Host header, or null.</param>
        /// <param name="mainServer">Main server row, or null.</param>
        public static bool IsAllowedHost(string? cmd, string? requestHost, Server? mainServer)
        {
            if (string.IsNullOrWhiteSpace(cmd) || !Uri.TryCreate(cmd.Trim(), UriKind.Absolute, out var uri))
            {
                return false;
            }

            var host = NormalizeHost(uri.Host);

            if (host.Length == 0)
            {
                return false;
            }

            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address))
            {
                return true;
            }

            var requestHostName = HostOf(requestHost);

            if (requestHostName is not null
                && string.Equals(host, requestHostName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(host, MainServer.FallbackIp, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (mainServer is not null)
            {
                if (string.Equals(host, mainServer.Ip, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(host, mainServer.Name, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(mainServer.Hostname)
                        && string.Equals(host, mainServer.Hostname.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether the parsed command's host matches the trusted-proxy-aware authority the generated
        /// URL is built from. The resolved authority host is the forwarded host only when the
        /// immediate peer is a configured trusted proxy; an untrusted forwarded header is ignored,
        /// exactly like <see cref="PublicApiRequestAuthority.Resolve"/>.
        /// </summary>
        /// <param name="cmd">Raw command value already validated by <see cref="TryParseTarget"/>.</param>
        /// <param name="remoteAddress">Immediate socket peer address, or null.</param>
        /// <param name="host">Request Host header value, or null.</param>
        /// <param name="scheme">Request scheme, or null.</param>
        /// <param name="forwardedHost">Raw X-Forwarded-Host header, or null.</param>
        /// <param name="forwardedProto">Raw X-Forwarded-Proto header, or null.</param>
        /// <param name="trustedProxies">Configured trusted proxy entries, or null.</param>
        /// <param name="mainServer">Main server row, or null.</param>
        public static bool IsAllowedHostForRequest(
            string? cmd,
            string? remoteAddress,
            string? host,
            string? scheme,
            string? forwardedHost,
            string? forwardedProto,
            IReadOnlyList<string>? trustedProxies,
            Server? mainServer)
        {
            if (string.IsNullOrWhiteSpace(cmd))
            {
                return false;
            }

            var authority = PublicApiRequestAuthority.Resolve(
                remoteAddress,
                host,
                scheme,
                forwardedHost,
                forwardedProto,
                trustedProxies);

            string? authorityHost = null;

            if (Uri.TryCreate(authority, UriKind.Absolute, out var authorityUri))
            {
                authorityHost = authorityUri.Host;
            }

            return IsAllowedHost(cmd, authorityHost, mainServer);
        }

        private static string NormalizeHost(string? host)
        {
            var value = host?.Trim() ?? string.Empty;

            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                value = value[1..^1];
            }

            return value;
        }

        private static string? HostOf(string? requestHost)
        {
            if (string.IsNullOrWhiteSpace(requestHost))
            {
                return null;
            }

            var value = requestHost.Trim();

            if (value.StartsWith('['))
            {
                var end = value.IndexOf(']');

                return end > 1 ? value[1..end] : value;
            }

            var colon = value.IndexOf(':');

            return colon >= 0 ? value[..colon] : value;
        }
    }
}
