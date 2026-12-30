using Fluxy.Core.PublicAccess.Enums;

namespace Fluxy.API.Middleware
{
    /// <summary>
    /// Marks a public controller or action with the access credential it resolves and the one
    /// neutral 404 refusal code/message the shared guard answers with.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class PublicApiEndpointAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiEndpointAttribute"/> class.
        /// </summary>
        /// <param name="accessKind">Access credential the endpoint resolves.</param>
        /// <param name="refusalCode">Opaque neutral refusal code.</param>
        /// <param name="refusalMessage">Neutral refusal sentence.</param>
        /// <param name="allowInactiveSubscription">
        /// When true, a known subscription whose computed status is Expired or Blocked is still
        /// admitted past the status gate (base-info exception); every other rule still applies.
        /// </param>
        public PublicApiEndpointAttribute(
            PublicApiAccessKind accessKind,
            string refusalCode,
            string refusalMessage,
            bool allowInactiveSubscription = false)
        {
            AccessKind = accessKind;
            RefusalCode = refusalCode;
            RefusalMessage = refusalMessage;
            AllowInactiveSubscription = allowInactiveSubscription;
        }

        /// <summary>Access credential the endpoint resolves.</summary>
        public PublicApiAccessKind AccessKind { get; }

        /// <summary>Opaque neutral refusal code.</summary>
        public string RefusalCode { get; }

        /// <summary>Neutral refusal sentence.</summary>
        public string RefusalMessage { get; }

        /// <summary>
        /// Whether the endpoint admits a known subscription whose status is Expired or Blocked.
        /// </summary>
        public bool AllowInactiveSubscription { get; }

        /// <summary>The metadata the guard middleware reads.</summary>
        public PublicApiEndpointMetadata Metadata => new()
        {
            AccessKind = AccessKind,
            RefusalCode = RefusalCode,
            RefusalMessage = RefusalMessage,
            AllowInactiveSubscription = AllowInactiveSubscription
        };
    }
}
