namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One active series as the client list and detail draw it.
    /// </summary>
    /// <remarks>
    /// State, category id, counts, release date, rating, metadata, transcoding references,
    /// bouquet membership and every source-adjacent field are deliberately absent.
    /// </remarks>
    public sealed record ClientSeriesItemResponse
    {
        /// <summary>Identifier of the series, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Address of the portrait cover, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }
    }
}
