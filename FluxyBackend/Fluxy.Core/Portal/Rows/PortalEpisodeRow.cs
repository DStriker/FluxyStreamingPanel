namespace Fluxy.Core.Portal.Rows
{
    /// <summary>
    /// Safe projection of one visible active episode (under an active visible series) for the
    /// portal series/episode lists. Carries no source/admin/private columns.
    /// </summary>
    public sealed record PortalEpisodeRow
    {
        /// <summary>Episode identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Series identifier.</summary>
        public required Guid SeriesId { get; init; }

        /// <summary>Season number, counted from one.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Episode number inside the season, counted from one.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }

        /// <summary>Episode image URL, or null.</summary>
        public string? ImageUrl { get; init; }

        /// <summary>Synopsis, or null.</summary>
        public string? Plot { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>Rating 0..10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
