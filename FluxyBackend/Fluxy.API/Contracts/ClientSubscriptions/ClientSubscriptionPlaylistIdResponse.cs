using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>The answer to the client's playlist-id generator request.</summary>
    /// <remarks>
    /// A body of its own rather than a full subscription, because the request writes nothing: the
    /// settings screen shows the generated identifier and asks before replacing the stored one.
    /// The shape matches the admin and reseller generator responses without reusing their DTO.
    /// </remarks>
    public sealed record ClientSubscriptionPlaylistIdResponse
    {
        /// <summary>A fresh 32-character lower-case hexadecimal identifier no subscription holds.</summary>
        public required string PlaylistId { get; init; }

        /// <summary>Length of a playlist id, so a client can validate without its own constant.</summary>
        public static int Length => SubscriptionLimits.PlaylistIdLength;
    }
}
