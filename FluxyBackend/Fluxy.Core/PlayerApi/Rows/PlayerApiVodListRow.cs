namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one visible active on-demand item in a list.
    /// </summary>
    public sealed record PlayerApiVodListRow
    {
        /// <summary>Item identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Category identifier.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Portrait cover address, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }

        /// <summary>Creation timestamp from the audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
