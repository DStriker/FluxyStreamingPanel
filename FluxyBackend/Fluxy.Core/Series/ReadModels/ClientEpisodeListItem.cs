namespace Fluxy.Core.Series.ReadModels
{
    /// <summary>
    /// One active episode as the client catalogue list shows it: only the fields a client
    /// draws.
    /// </summary>
    /// <remarks>
    /// Source, image address, state, delivery kind, metadata and catalogue references are
    /// deliberately absent; the read only selects active episodes of an active parent.
    /// </remarks>
    public sealed record ClientEpisodeListItem
    {
        /// <summary>Identifier of the episode.</summary>
        public required Guid Id { get; init; }

        /// <summary>Season the episode belongs to.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Number of the episode inside its season.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }
    }
}
