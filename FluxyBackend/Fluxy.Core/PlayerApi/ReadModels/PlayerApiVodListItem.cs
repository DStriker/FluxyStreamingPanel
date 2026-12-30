namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One visible active on-demand item in a Player API list.
    /// </summary>
    public sealed record PlayerApiVodListItem
    {
        /// <summary>Item identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Category the item is filed under.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Portrait cover address, or null.</summary>
        public string? CoverImageUrl { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }

        /// <summary>Creation timestamp from the existing audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
