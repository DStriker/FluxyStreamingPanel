namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// The identifier-editing capability for the three services, as the client detail screen reads
    /// it.
    /// </summary>
    public sealed record ClientIdentifierEditing
    {
        /// <summary>Capability for the playlist identifier.</summary>
        public required ClientIdentifierEditCapability Playlist { get; init; }

        /// <summary>Capability for the MAG MAC.</summary>
        public required ClientIdentifierEditCapability Mag { get; init; }

        /// <summary>Capability for the Enigma2 MAC.</summary>
        public required ClientIdentifierEditCapability Enigma2 { get; init; }
    }
}
