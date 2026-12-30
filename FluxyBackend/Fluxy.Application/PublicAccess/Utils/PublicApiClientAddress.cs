using System.Net;
using Fluxy.Application.Users.Utils;

namespace Fluxy.Application.PublicAccess.Utils
{
    /// <summary>
    /// Resolves the client address a public-API request is attributed to.
    /// </summary>
    /// <remarks>
    /// <c>RemoteIpAddress</c> is the truth. <c>X-Forwarded-For</c> is trusted only when the
    /// immediate peer is in the configured trusted-proxy list. Standard proxy handling then walks
    /// the forwarded chain from right to left, skipping entries that are themselves trusted
    /// proxies, and takes the first untrusted valid address (falling back to the immediate peer
    /// when every entry is trusted or invalid). Walking from the right is what stops a client
    /// from spoofing a left-most address through a proxy that appends the real peer.
    /// <c>X-Forwarded-Proto</c> is deliberately untouched here: the pipeline's existing TLS-marker
    /// logic owns that header.
    /// </remarks>
    public static class PublicApiClientAddress
    {
        /// <summary>Address used when the host exposes no socket peer.</summary>
        public const string UnknownClient = "unknown";

        /// <summary>
        /// Resolves the client address from the socket peer and optional forwarded header.
        /// </summary>
        /// <param name="remoteAddress">Immediate socket peer address, or null.</param>
        /// <param name="forwardedFor">Raw <c>X-Forwarded-For</c> header value, or null.</param>
        /// <param name="trustedProxies">Configured trusted proxy IP/CIDR entries.</param>
        public static string Resolve(
            string? remoteAddress,
            string? forwardedFor,
            IReadOnlyList<string>? trustedProxies)
        {
            var remoteText = remoteAddress?.Trim();

            if (!IPAddress.TryParse(remoteText, out var remote))
            {
                return string.IsNullOrEmpty(remoteText) ? UnknownClient : remoteText;
            }

            var canonicalRemote = remote.ToString();

            if (string.IsNullOrWhiteSpace(forwardedFor)
                || trustedProxies is null
                || trustedProxies.Count == 0)
            {
                return canonicalRemote;
            }

            var proxyEntries = trustedProxies
                .Select(LoginGuardPolicy.NormalizeIpEntry)
                .Where(entry => entry is not null)
                .Cast<string>()
                .ToList();

            var isTrusted = proxyEntries.Any(entry => LoginGuardPolicy.MatchesEntry(entry, remote));

            if (!isTrusted)
            {
                return canonicalRemote;
            }

            var forwardedParts = forwardedFor
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .ToArray();

            for (var index = forwardedParts.Length - 1; index >= 0; index--)
            {
                if (!IPAddress.TryParse(forwardedParts[index], out var forwarded))
                {
                    continue;
                }

                if (proxyEntries.Any(entry => LoginGuardPolicy.MatchesEntry(entry, forwarded)))
                {
                    continue;
                }

                return forwarded.ToString();
            }

            return canonicalRemote;
        }
    }
}
