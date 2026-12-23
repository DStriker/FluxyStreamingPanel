namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One active audio stream as the client catalogue draws it.
    /// </summary>
    /// <remarks>
    /// State, kind, category id, active source, sources, restream parameters and every server
    /// or transcoding reference are deliberately absent.
    /// </remarks>
    public sealed record ClientAudioStreamItemResponse
    {
        /// <summary>Identifier of the stream, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Address the icon is fetched from, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }
    }
}
