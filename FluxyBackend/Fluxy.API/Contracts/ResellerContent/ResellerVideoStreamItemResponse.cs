namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>
    /// One row of the reseller video streams table: only the fields the panel draws.
    /// </summary>
    /// <remarks>
    /// No source, active source, restream parameter or programme guide identifier travels here.
    /// <see cref="HasEpg"/> is the one derived flag, computed from both guide halves.
    /// </remarks>
    public sealed record ResellerVideoStreamItemResponse
    {
        /// <summary>Identifier of the stream, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Stream state, as the enum member name.</summary>
        public required string Status { get; init; }

        /// <summary>Stream kind, as the enum member name.</summary>
        public required string Type { get; init; }

        /// <summary>Identifier of the category, as text.</summary>
        public required string CategoryId { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Address the icon is fetched from, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Whether the stream carries a programme guide at all.</summary>
        public required bool HasEpg { get; init; }
    }
}
