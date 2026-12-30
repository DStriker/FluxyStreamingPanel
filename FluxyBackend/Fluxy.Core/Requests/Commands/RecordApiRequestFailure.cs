using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.Requests.Commands
{
    /// <summary>
    /// A guard refusal handed to the failure recorder before its network snapshot is taken.
    /// </summary>
    /// <remarks>
    /// The recorder resolves the GeoIP snapshot itself so every refusal row is written from one
    /// place. The content snapshot is omitted in P0 because the public guard only protects public
    /// surfaces that expose no content identity yet.
    /// </remarks>
    public sealed record RecordApiRequestFailure
    {
        /// <summary>Resolved client address the request came from.</summary>
        public required string Ip { get; init; }

        /// <summary>Opaque access parameter the request named, or null when it named none.</summary>
        public string? SubscriptionData { get; init; }

        /// <summary>Why the request was refused.</summary>
        public required ApiRequestFailureReason Reason { get; init; }

        /// <summary>English sentence describing the refusal.</summary>
        public required string Description { get; init; }
    }
}
