using Fluxy.Core.Requests.Enums;

namespace Fluxy.Application.PublicAccess.Utils
{
    /// <summary>
    /// The English sentence stored on a refused public-API request's failure row.
    /// </summary>
    public static class PublicApiDescriptions
    {
        /// <summary>Describes one refusal reason in operator-readable English.</summary>
        /// <param name="reason">The refusal's reason.</param>
        public static string Describe(ApiRequestFailureReason reason) => reason switch
        {
            ApiRequestFailureReason.UnknownId => "The request named an unknown access identifier.",
            ApiRequestFailureReason.GeoIpViolation => "The request failed the login guard network policy.",
            ApiRequestFailureReason.AuthFailed => "The request did not provide the required access parameters.",
            ApiRequestFailureReason.TooManyConnections => "The subscription has reached its connection limit.",
            ApiRequestFailureReason.SubscriptionExpired => "The subscription behind the request has expired.",
            ApiRequestFailureReason.UserBlocked => "The account behind the request is blocked.",
            ApiRequestFailureReason.RateLimited => "The request exceeded the public API rate limit.",
            ApiRequestFailureReason.Blacklisted => "The request matched an active blacklist entry.",
            ApiRequestFailureReason.UserAgentRequired => "The request did not provide a required User-Agent header.",
            ApiRequestFailureReason.IpRestricted => "The client address is not allowed by the subscription's IP allowlist.",
            ApiRequestFailureReason.UserAgentRestricted => "The client user agent is not allowed by the subscription's user-agent allowlist.",
            ApiRequestFailureReason.CountryRestricted => "The client country does not match the subscription's pinned country.",
            ApiRequestFailureReason.IspRestricted => "The client provider does not match the subscription's pinned provider.",
            ApiRequestFailureReason.StreamUnavailable => "The requested stream has no working source.",
            _ => "The public API request was refused."
        };
    }
}
