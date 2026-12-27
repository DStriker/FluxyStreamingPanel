using System.Net;
using System.Net.Sockets;
using Fluxy.Core.Epg.Enums;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// The target policy one guide fetch passes before any HTTP handler is invoked: an absolute
    /// http(s) address whose host resolves only to public, non-local addresses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The check resolves the host and examines every returned address before the request is
    /// sent, so loopback, private, link-local, unique-local, unspecified, multicast, CGNAT and
    /// cloud-metadata targets are refused before a socket is opened. An IPv4-mapped IPv6
    /// address is judged by its IPv4 form. There is deliberately no private-network allowlist:
    /// a guide source is an operator-configured deployment address, and an installation that
    /// needs an internal feed has no supported exception in this pass.
    /// </para>
    /// <para>
    /// The pre-flight resolution leaves a DNS-rebinding race: the handler resolves the name
    /// again. Redirects are disabled and the download, decompression and time are bounded, so
    /// the race is accepted and documented rather than hidden behind a second resolution this
    /// implementation cannot pin.
    /// </para>
    /// </remarks>
    public static class EpgSourceTargetPolicy
    {
        /// <summary>
        /// Parses an address as an absolute http(s) URL and strips any userinfo from the URI
        /// that will actually be requested.
        /// </summary>
        /// <param name="sourceUrl">Address configured on the guide source.</param>
        /// <param name="uri">Parsed URI when the method returns true.</param>
        /// <returns>True when the value is an absolute http or https URL with a host.</returns>
        public static bool TryParseHttpUri(string? sourceUrl, out Uri uri)
        {
            uri = null!;

            if (string.IsNullOrWhiteSpace(sourceUrl)
                || !Uri.TryCreate(sourceUrl.Trim(), UriKind.Absolute, out var parsed))
            {
                return false;
            }

            if (parsed.Scheme is not ("http" or "https")
                || string.IsNullOrWhiteSpace(parsed.Host))
            {
                return false;
            }

            uri = parsed;

            return true;
        }

        /// <summary>
        /// Returns the same request URI with any userinfo removed, so no credential from a
        /// configured address reaches the handler or a log.
        /// </summary>
        /// <param name="uri">Parsed absolute http(s) URI.</param>
        public static Uri StripUserInfo(Uri uri)
        {
            if (string.IsNullOrEmpty(uri.UserInfo))
            {
                return uri;
            }

            var builder = new UriBuilder(uri)
            {
                UserName = string.Empty,
                Password = string.Empty
            };

            return builder.Uri;
        }

        /// <summary>
        /// Validates an address and resolves its host, refusing any non-public target.
        /// </summary>
        /// <param name="sourceUrl">Address configured on the guide source.</param>
        /// <param name="cancellationToken">Token to cancel the resolution.</param>
        /// <returns>
        /// Null when the target is allowed, otherwise the failure category:
        /// <see cref="EpgRefreshFailure.InvalidUrl"/>,
        /// <see cref="EpgRefreshFailure.BlockedTarget"/> or
        /// <see cref="EpgRefreshFailure.UnresolvableTarget"/>.
        /// </returns>
        public static async Task<EpgRefreshFailure?> ValidateAsync(
            string? sourceUrl,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryParseHttpUri(sourceUrl, out var uri))
            {
                return EpgRefreshFailure.InvalidUrl;
            }

            var host = uri.DnsSafeHost.Trim('[', ']');

            if (string.IsNullOrWhiteSpace(host))
            {
                return EpgRefreshFailure.InvalidUrl;
            }

            if (IPAddress.TryParse(host, out var literal))
            {
                return IsBlocked(literal) ? EpgRefreshFailure.BlockedTarget : null;
            }

            IPAddress[] addresses;

            try
            {
                addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is SocketException or ArgumentException)
            {
                return EpgRefreshFailure.UnresolvableTarget;
            }

            if (addresses.Length == 0)
            {
                return EpgRefreshFailure.UnresolvableTarget;
            }

            return addresses.Any(IsBlocked) ? EpgRefreshFailure.BlockedTarget : null;
        }

        /// <summary>
        /// Whether an address lies in a range the fetcher refuses to reach.
        /// </summary>
        /// <param name="address">Resolved or literal address to judge.</param>
        /// <returns>True when the address must not be contacted.</returns>
        public static bool IsBlocked(IPAddress address)
        {
            if (address.AddressFamily == AddressFamily.InterNetworkV6
                && address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = address.GetAddressBytes();
                var first = bytes[0];
                var second = bytes[1];

                return first == 0                                      // 0.0.0.0/8
                    || first == 10                                    // 10.0.0.0/8
                    || (first == 100 && second is >= 64 and <= 127)   // 100.64.0.0/10 CGNAT
                    || first == 127                                   // 127.0.0.0/8 loopback
                    || (first == 169 && second == 254)                // 169.254.0.0/16 link-local
                    || (first == 172 && second is >= 16 and <= 31)    // 172.16.0.0/12
                    || (first == 192 && second == 168)                // 192.168.0.0/16
                    || first >= 224;                                  // multicast and reserved
            }

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (address.Equals(IPAddress.IPv6Loopback)
                    || address.Equals(IPAddress.IPv6None)
                    || address.IsIPv6LinkLocal
                    || address.IsIPv6Multicast
                    || address.IsIPv6SiteLocal)
                {
                    return true;
                }

                var bytes = address.GetAddressBytes();

                // fc00::/7 unique-local.
                return (bytes[0] & 0xFE) == 0xFC;
            }

            return true;
        }
    }
}
