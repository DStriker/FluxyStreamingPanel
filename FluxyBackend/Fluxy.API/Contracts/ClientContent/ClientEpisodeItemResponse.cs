namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One active episode as the client catalogue draws it.
    /// </summary>
    /// <remarks>
    /// Source, image address, state, delivery kind, metadata and every catalogue reference are
    /// deliberately absent.
    /// </remarks>
    public sealed record ClientEpisodeItemResponse
    {
        /// <summary>Identifier of the episode, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Season the episode belongs to.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Number of the episode inside its season.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }
    }
}
