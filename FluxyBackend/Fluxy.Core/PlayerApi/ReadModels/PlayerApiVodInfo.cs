namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One visible active on-demand item's detail, projected without any source or admin field.
    /// </summary>
    public sealed record PlayerApiVodInfo
    {
        /// <summary>Item identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Category the item is filed under.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Genres in stored order.</summary>
        public required IReadOnlyList<string> Genres { get; init; }

        /// <summary>Portrait cover address, or null.</summary>
        public string? CoverImageUrl { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }

        /// <summary>IMDb identifier, or null.</summary>
        public string? ImdbId { get; init; }

        /// <summary>Wide background picture address, or null.</summary>
        public string? BackdropUrl { get; init; }

        /// <summary>Synopsis, or null.</summary>
        public string? Description { get; init; }

        /// <summary>Cast in stored order.</summary>
        public required IReadOnlyList<string> Cast { get; init; }

        /// <summary>Director, or null.</summary>
        public string? Director { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>ISO 3166-1 alpha-2 country code, or null.</summary>
        public string? Country { get; init; }

        /// <summary>Creation timestamp from the existing audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
