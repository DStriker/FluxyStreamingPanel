namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One active video stream as the client catalogue draws it.
    /// </summary>
    /// <remarks>
    /// State, kind, category id, programme guide flags, active source, sources, files, restream
    /// parameters and every server or transcoding reference are deliberately absent.
    /// </remarks>
    public sealed record ClientVideoStreamItemResponse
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
