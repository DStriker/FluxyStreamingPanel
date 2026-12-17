namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// What a reseller bulk operation carries: which operation, over which rows, and the server a
    /// server change names.
    /// </summary>
    /// <remarks>
    /// The action arrives as text so the service can refuse the four admin-only operations by
    /// name. The identifiers arrive as text so parsing happens where a refusal can name the field,
    /// and a blank or malformed id can be answered under <c>ids</c>.
    /// </remarks>
    public sealed record BulkResellerSubscriptionsRequest
    {
        /// <summary>
        /// The operation to run, as text: <c>prolong</c>, <c>change-server</c>,
        /// <c>clear-server</c>, <c>delete-playlist</c>, <c>delete-mag</c> or
        /// <c>delete-enigma2</c>.
        /// </summary>
        public string? Action { get; init; }

        /// <summary>
        /// The subscriptions to act on, as uuids. At most one page, and duplicates collapse.
        /// </summary>
        public IReadOnlyList<string>? Ids { get; init; }

        /// <summary>Destination server of a <c>change-server</c>, as a uuid.</summary>
        public string? ServerId { get; init; }
    }
}
