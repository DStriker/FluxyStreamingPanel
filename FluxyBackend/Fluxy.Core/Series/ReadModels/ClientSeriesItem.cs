namespace Fluxy.Core.Series.ReadModels
{
    /// <summary>
    /// One active series as the client catalogue detail shows it: only the fields a client
    /// draws.
    /// </summary>
    /// <remarks>
    /// Metadata, transcoding references, bouquet membership and every state flag are
    /// deliberately absent: an inactive row never reaches this shape, so a client cannot learn
    /// that it exists or what it carries.
    /// </remarks>
    public sealed record ClientSeriesItem
    {
        /// <summary>Identifier of the series.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Address of the portrait cover, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Display name of the category the series is filed under.</summary>
        public required string CategoryName { get; init; }
    }
}
