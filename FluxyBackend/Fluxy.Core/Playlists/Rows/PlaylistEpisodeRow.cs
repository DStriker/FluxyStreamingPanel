namespace Fluxy.Core.Playlists.Rows
{
    /// <summary>
    /// One active episode of a visible series, ordered season/episode/identifier.
    /// </summary>
    public sealed record PlaylistEpisodeRow
    {
        /// <summary>Series the episode belongs to.</summary>
        public required Guid SeriesId { get; init; }

        /// <summary>Identifier of the episode.</summary>
        public required Guid Id { get; init; }

        /// <summary>Season the episode belongs to, counted from one.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Episode number inside its season, counted from one.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null when the operator recorded none.</summary>
        public string? Name { get; init; }

        /// <summary>Public episode image URL, or null.</summary>
        public string? ImageUrl { get; init; }
    }
}
