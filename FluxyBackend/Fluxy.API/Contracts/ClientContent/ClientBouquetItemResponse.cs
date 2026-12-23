namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>
    /// One bouquet as the client catalogue draws it: its name and active content counts.
    /// </summary>
    /// <remarks>
    /// Position, membership rows and every server relation are deliberately absent; only the
    /// active content the bouquet holds is counted.
    /// </remarks>
    public sealed record ClientBouquetItemResponse
    {
        /// <summary>Identifier of the bouquet, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name of the bouquet.</summary>
        public required string Name { get; init; }

        /// <summary>How many active video streams the bouquet holds.</summary>
        public required int VideoStreamCount { get; init; }

        /// <summary>How many active audio streams the bouquet holds.</summary>
        public required int AudioStreamCount { get; init; }

        /// <summary>How many active on-demand videos the bouquet holds.</summary>
        public required int VideoOnDemandCount { get; init; }

        /// <summary>How many active series the bouquet holds.</summary>
        public required int SeriesCount { get; init; }
    }
}
