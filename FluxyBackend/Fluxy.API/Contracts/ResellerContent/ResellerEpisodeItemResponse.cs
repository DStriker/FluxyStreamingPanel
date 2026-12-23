namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>
    /// One row of the reseller episode table: the safe allowlist only.
    /// </summary>
    /// <remarks>
    /// Source and image address are deliberately absent; the reseller surface never carries a
    /// playback path.
    /// </remarks>
    public sealed record ResellerEpisodeItemResponse
    {
        /// <summary>Identifier of the episode, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Identifier of the series, as text.</summary>
        public required string SeriesId { get; init; }

        /// <summary>Season the episode belongs to.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Number of the episode inside its season.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }

        /// <summary>Episode state, as the enum member name.</summary>
        public required string Status { get; init; }

        /// <summary>Delivery kind, as the enum member name.</summary>
        public required string Type { get; init; }

        /// <summary>Release date as <c>yyyy-MM-dd</c>, or null.</summary>
        public string? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
