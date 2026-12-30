namespace Fluxy.Core.Playlists.Rows
{
    /// <summary>
    /// One active on-demand item of one effective bouquet, shaped for the playlist document.
    /// </summary>
    public sealed record PlaylistVodRow
    {
        /// <summary>Bouquet the membership belongs to.</summary>
        public required Guid BouquetId { get; init; }

        /// <summary>Identifier of the on-demand item.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name of the item.</summary>
        public required string Name { get; init; }

        /// <summary>Display name of the category the item is filed under.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Public poster URL, or null.</summary>
        public string? PosterUrl { get; init; }
    }
}
