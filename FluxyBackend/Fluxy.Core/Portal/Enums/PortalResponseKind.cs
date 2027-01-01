namespace Fluxy.Core.Portal.Enums
{
    /// <summary>
    /// The HTTP response shape a portal action resolved to.
    /// </summary>
    /// <remarks>
    /// <see cref="Json"/> is the Stalker <c>{"js": ...}</c> success envelope;
    /// <see cref="AuthorizationFailed"/> and <see cref="AccessDenied"/> are the two fixed
    /// <c>text/plain</c> bodies; <see cref="NotFound"/> is the neutral <c>portal_not_found</c>
    /// envelope for an unknown type or action on an authenticated request.
    /// </remarks>
    public enum PortalResponseKind
    {
        /// <summary>A 200 JSON <c>{"js": ...}</c> body.</summary>
        Json = 0,

        /// <summary>A 200 <c>text/plain</c> body <c>Authorization failed.</c>.</summary>
        AuthorizationFailed = 1,

        /// <summary>A 200 <c>text/plain</c> body <c>Access denied.</c>.</summary>
        AccessDenied = 2,

        /// <summary>A neutral 404 <c>portal_not_found</c> JSON envelope.</summary>
        NotFound = 3
    }
}
