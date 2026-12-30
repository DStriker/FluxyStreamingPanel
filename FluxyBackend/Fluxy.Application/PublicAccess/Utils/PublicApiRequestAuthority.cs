using System.Net;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.Servers.Utils;

namespace Fluxy.Application.PublicAccess.Utils
{
    /// <summary>
    /// Resolves the public base URL (<c>scheme://authority</c>) generated playlist links are built
    /// from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request's own Host header and scheme are the truth. <c>X-Forwarded-Host</c> and
    /// <c>X-Forwarded-Proto</c> are trusted only when the immediate socket peer matches the
    /// configured <c>PublicApi:TrustedProxies</c> list, using the same IP/CIDR normalization as the
    /// public client-address resolver. Untrusted forwarded headers are ignored entirely.
    /// </para>
    /// <para>
    /// The first comma-separated value of each forwarded header is used. A forwarded host is
    /// accepted only when it looks like a host with an optional port (letters, digits, dots,
    /// dashes, brackets and colons) so a header cannot inject a path, whitespace or CR/LF into a
    /// generated link; an invalid forwarded host falls back to the request Host header and an
    /// invalid or blank host falls back to <c>MainServer.FallbackIp:FallbackPort</c>. A forwarded
    /// protocol is accepted only when it is <c>http</c> or <c>https</c>; otherwise the request
    /// scheme is used. This helper only builds public playlist links - it does not change the
    /// pipeline's TLS or redirect behaviour.
    /// </para>
    /// </remarks>
    public static class PublicApiRequestAuthority
    {
        /// <summary>Scheme used only when the request carries none that is valid.</summary>
        public const string FallbackScheme = "http";

        /// <summary>
        /// Resolves the base URL for one public request.
        /// </summary>
        /// <param name="remoteAddress">Immediate socket peer address, or null.</param>
        /// <param name="host">Request Host header value (with port when present), or null.</param>
        /// <param name="scheme">Request scheme, or null.</param>
        /// <param name="forwardedHost">Raw <c>X-Forwarded-Host</c> header value, or null.</param>
        /// <param name="forwardedProto">Raw <c>X-Forwarded-Proto</c> header value, or null.</param>
        /// <param name="trustedProxies">Configured trusted proxy IP/CIDR entries, or null.</param>
        public static string Resolve(
            string? remoteAddress,
            string? host,
            string? scheme,
            string? forwardedHost,
            string? forwardedProto,
            IReadOnlyList<string>? trustedProxies)
        {
            var trusted = IsTrustedProxy(remoteAddress, trustedProxies);

            var authority = trusted ? FirstValue(forwardedHost, requireHostShape: true) : null;
            authority ??= FirstValue(host, requireHostShape: true);
            authority ??= MainServer.FallbackIp + ":" + MainServer.FallbackPort;

            var forwardedScheme = trusted ? FirstValue(forwardedProto, requireHostShape: false) : null;
            var resolvedScheme = IsValidScheme(forwardedScheme)
                ? forwardedScheme
                : IsValidScheme(scheme?.Trim()) ? scheme!.Trim() : FallbackScheme;

            return $"{resolvedScheme!.ToLowerInvariant()}://{authority}";
        }

        private static bool IsTrustedProxy(string? remoteAddress, IReadOnlyList<string>? trustedProxies)
        {
            if (trustedProxies is null
                || trustedProxies.Count == 0
                || !IPAddress.TryParse(remoteAddress?.Trim(), out var remote))
            {
                return false;
            }

            foreach (var entry in trustedProxies)
            {
                var normalized = LoginGuardPolicy.NormalizeIpEntry(entry);

                if (normalized is not null && LoginGuardPolicy.MatchesEntry(normalized, remote))
                {
                    return true;
                }
            }

            return false;
        }

        private static string? FirstValue(string? raw, bool requireHostShape)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var first = raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .FirstOrDefault(part => part.Length > 0);

            if (first is null)
            {
                return null;
            }

            return requireHostShape
                ? (IsValidHostShape(first) ? first : null)
                : first;
        }

        private static bool IsValidScheme(string? value)
            => value is not null
                && (value.Equals("http", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("https", StringComparison.OrdinalIgnoreCase));

        private static bool IsValidHostShape(string value)
        {
            foreach (var character in value)
            {
                if (!(char.IsAsciiLetterOrDigit(character)
                    || character is '.' or '-' or ':' or '[' or ']'))
                {
                    return false;
                }
            }

            return value.Length > 0;
        }
    }
}
