namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One active on-demand item as the client catalogue draws it.
    /// </summary>
    /// <remarks>
    /// State, kind, category id, source, subtitle, playback and image addresses, metadata,
    /// ratings and every server or transcoding reference are deliberately absent.
    /// </remarks>
    public sealed record ClientVodItemResponse
    {
        /// <summary>Identifier of the item, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Address of the portrait cover, or null.</summary>
        public string? PosterUrl { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }
    }
}
