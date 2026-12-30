namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one active episode of a series.
    /// </summary>
    public sealed record PlayerApiEpisodeRow
    {
        /// <summary>Episode identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Season number.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Episode number.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }

        /// <summary>IMDb identifier, or null.</summary>
        public string? ImdbId { get; init; }

        /// <summary>Episode image address, or null.</summary>
        public string? ImageUrl { get; init; }

        /// <summary>Synopsis, or null.</summary>
        public string? Plot { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
