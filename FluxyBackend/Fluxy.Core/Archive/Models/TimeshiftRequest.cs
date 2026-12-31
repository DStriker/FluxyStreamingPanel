namespace Fluxy.Core.Archive.Models
{
    /// <summary>
    /// The raw request facts one public timeshift call needs after the guard resolved the
    /// subscription.
    /// </summary>
    public sealed record TimeshiftRequest
    {
        /// <summary>Subscription resolved by the shared guard.</summary>
        public required Guid SubscriptionId { get; init; }

        /// <summary>Raw stream identifier from the route; parsed by the service.</summary>
        public required string TargetId { get; init; }

        /// <summary>Raw duration segment in minutes; parsed strictly by the service.</summary>
        public required string DurationMinutes { get; init; }

        /// <summary>Raw start date path segment; decoded once by the framework.</summary>
        public required string StartDate { get; init; }

        /// <summary>Raw <c>Range</c> header, or null when the client sent none.</summary>
        public string? RawRangeHeader { get; init; }

        /// <summary>Client address resolved by the guard, or the socket peer fallback.</summary>
        public required string ClientAddress { get; init; }

        /// <summary>Raw <c>User-Agent</c> header value, or null when absent.</summary>
        public string? UserAgent { get; init; }
    }
}
