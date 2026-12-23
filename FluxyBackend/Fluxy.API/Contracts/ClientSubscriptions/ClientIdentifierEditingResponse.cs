namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// The identifier-editing capability for the three services on one client subscription.
    /// </summary>
    public sealed record ClientIdentifierEditingResponse
    {
        /// <summary>Capability for the playlist identifier.</summary>
        public required ClientIdentifierEditCapabilityResponse Playlist { get; init; }

        /// <summary>Capability for the MAG MAC.</summary>
        public required ClientIdentifierEditCapabilityResponse Mag { get; init; }

        /// <summary>Capability for the Enigma2 MAC.</summary>
        public required ClientIdentifierEditCapabilityResponse Enigma2 { get; init; }
    }
}
