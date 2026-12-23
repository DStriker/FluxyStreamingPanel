namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>
    /// One row of the reseller on-demand table: only the fields the panel draws.
    /// </summary>
    /// <remarks>
    /// No source, subtitle address, metadata body, transcoding reference or bouquet list
    /// travels here.
    /// </remarks>
    public sealed record ResellerVodItemResponse
    {
        /// <summary>Identifier of the item, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Item state, as the enum member name.</summary>
        public required string Status { get; init; }

        /// <summary>Delivery kind, as the enum member name.</summary>
        public required string Type { get; init; }

        /// <summary>Identifier of the category, as text.</summary>
        public required string CategoryId { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Address of the portrait cover, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Release date as <c>yyyy-MM-dd</c>, or null.</summary>
        public string? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
