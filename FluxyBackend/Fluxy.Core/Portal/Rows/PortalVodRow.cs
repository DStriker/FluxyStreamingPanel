namespace Fluxy.Core.Portal.Rows
{
    /// <summary>
    /// Safe projection of one visible active on-demand item for the portal VOD lists. Carries no
    /// source/admin/private columns.
    /// </summary>
    public sealed record PortalVodRow
    {
        /// <summary>Item identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Category identifier.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Category display name.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Poster URL, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Backdrop URL, or null.</summary>
        public string? BackdropUrl { get; init; }

        /// <summary>Synopsis, or null.</summary>
        public string? Plot { get; init; }

        /// <summary>Genres in operator order.</summary>
        public required IReadOnlyList<string> Genres { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>Rating 0..10, or null.</summary>
        public decimal? Rating { get; init; }

        /// <summary>Creation timestamp, the <c>added</c> sort key.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
