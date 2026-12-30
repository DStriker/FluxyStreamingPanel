namespace Fluxy.Core.Playlists.Rows
{
    /// <summary>
    /// One active series of one effective bouquet, shaped for the playlist document.
    /// </summary>
    public sealed record PlaylistSeriesRow
    {
        /// <summary>Bouquet the membership belongs to.</summary>
        public required Guid BouquetId { get; init; }

        /// <summary>Identifier of the series.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name of the series.</summary>
        public required string Name { get; init; }

        /// <summary>Display name of the category the series is filed under.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Public poster URL used as the episode logo fallback, or null.</summary>
        public string? PosterUrl { get; init; }
    }
}
