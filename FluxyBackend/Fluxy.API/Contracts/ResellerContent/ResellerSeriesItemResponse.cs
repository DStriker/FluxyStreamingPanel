namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>
    /// One series as the reseller list and detail draw it: the safe allowlist only.
    /// </summary>
    /// <remarks>
    /// The metadata body, the IMDb id, the backdrop, the transcoding profile, the bouquet
    /// memberships and every source-adjacent field are deliberately absent.
    /// </remarks>
    public sealed record ResellerSeriesItemResponse
    {
        /// <summary>Identifier of the series, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Series state, as the enum member name.</summary>
        public required string Status { get; init; }

        /// <summary>Identifier of the category, as text.</summary>
        public required string CategoryId { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Address of the portrait cover, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>The largest season number the series holds, or zero.</summary>
        public required int SeasonsCount { get; init; }

        /// <summary>How many episode rows the series holds.</summary>
        public required int EpisodesCount { get; init; }

        /// <summary>Release date as <c>yyyy-MM-dd</c>, or null.</summary>
        public string? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
