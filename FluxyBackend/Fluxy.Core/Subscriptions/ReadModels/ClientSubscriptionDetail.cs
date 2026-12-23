namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// One of the caller's own subscriptions as the client detail screen reads it: the shared
    /// detail plus the server-authoritative identifier-editing capability.
    /// </summary>
    public sealed record ClientSubscriptionDetail
    {
        /// <summary>The subscription detail, already narrowed to the caller.</summary>
        public required SubscriptionDetail Subscription { get; init; }

        /// <summary>Which service identifiers may be replaced by this client.</summary>
        public required ClientIdentifierEditing IdentifierEditing { get; init; }
    }
}
