namespace Fluxy.Core.Requests.Enums
{
    /// <summary>
    /// Why a public-API request was refused.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The numeric values are schema and append-only.</b> They are stored as a
    /// <c>smallint</c> and are already written into rows, so a member is added at the end and
    /// never renumbered; renumbering one would reinterpret every stored refusal as a different
    /// reason without a single query being made.
    /// </para>
    /// <para>
    /// <b>The wire vocabulary is the snake_case name, not the member name.</b> A query string and
    /// a response carry <c>unknown_id</c>, while the database stores the member as a
    /// <c>smallint</c>; <see cref="Fluxy.Core.Requests.Utils.ApiRequestFailureReasons"/> is the one
    /// place the two are tied together.
    /// </para>
    /// </remarks>
    public enum ApiRequestFailureReason
    {
        /// <summary>The request named an identifier this installation does not know.</summary>
        UnknownId = 0,

        /// <summary>The request came from an address the owner's login guard does not allow.</summary>
        GeoIpViolation = 1,

        /// <summary>The request named no valid access parameter.</summary>
        AuthFailed = 2,

        /// <summary>The subscription already held as many connections as it allows.</summary>
        TooManyConnections = 3,

        /// <summary>The subscription behind the request had expired.</summary>
        SubscriptionExpired = 4,

        /// <summary>The account behind the request was blocked.</summary>
        UserBlocked = 5,

        /// <summary>The request exceeded the public-API flood limit and was rate-limited.</summary>
        RateLimited = 6,

        /// <summary>The client address, provider or user agent matched an active blacklist entry.</summary>
        Blacklisted = 7,

        /// <summary>The installation requires a non-blank User-Agent header on public-API requests.</summary>
        UserAgentRequired = 8,

        /// <summary>The client address did not match the subscription's IP allowlist.</summary>
        IpRestricted = 9,

        /// <summary>The request's User-Agent did not match the subscription's user-agent allowlist.</summary>
        UserAgentRestricted = 10,

        /// <summary>The client's country did not match the subscription's pinned country.</summary>
        CountryRestricted = 11,

        /// <summary>The client's provider did not match the subscription's pinned provider.</summary>
        IspRestricted = 12,

        /// <summary>
        /// The request named a valid, visible stream whose source list produced no working source.
        /// </summary>
        StreamUnavailable = 13
    }
}
