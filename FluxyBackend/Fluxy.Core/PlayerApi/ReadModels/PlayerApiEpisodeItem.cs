namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One active episode inside a series info answer.
    /// </summary>
    public sealed record PlayerApiEpisodeItem
    {
        /// <summary>Episode identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Season number, counted from one.</summary>
        public required int Season { get; init; }

        /// <summary>Episode number inside the season, counted from one.</summary>
        public required int Episode { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }

        /// <summary>IMDb identifier, or null.</summary>
        public string? ImdbId { get; init; }

        /// <summary>Episode image address, or null.</summary>
        public string? ImageUrl { get; init; }

        /// <summary>Synopsis, or null.</summary>
        public string? Description { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
