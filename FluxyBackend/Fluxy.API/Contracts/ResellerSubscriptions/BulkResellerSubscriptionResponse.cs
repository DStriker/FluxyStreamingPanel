namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// The answer to a reseller bulk operation: what the run was called, how much of it landed,
    /// and how each row ended.
    /// </summary>
    public sealed record BulkResellerSubscriptionResponse
    {
        /// <summary>Machine readable outcome of the run as a whole.</summary>
        public required string Code { get; init; }

        /// <summary>English fallback sentence naming how much of it landed.</summary>
        public required string Message { get; init; }

        /// <summary>How many rows the operation actually changed.</summary>
        public required int Succeeded { get; init; }

        /// <summary>How many rows were refused.</summary>
        public required int Failed { get; init; }

        /// <summary>One entry per identifier the request named, in the order it was named.</summary>
        public required IReadOnlyList<BulkResellerSubscriptionItemResponse> Items { get; init; }
    }
}
