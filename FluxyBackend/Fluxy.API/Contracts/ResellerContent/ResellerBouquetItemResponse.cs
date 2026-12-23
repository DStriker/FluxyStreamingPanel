namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One bouquet row as the reseller panel draws it.</summary>
    public sealed record ResellerBouquetItemResponse
    {
        /// <summary>Identifier of the bouquet, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Position among the bouquets, lowest first.</summary>
        public required int SortOrder { get; init; }

        /// <summary>How many video streams the bouquet holds.</summary>
        public required int VideoStreamCount { get; init; }

        /// <summary>How many audio streams the bouquet holds.</summary>
        public required int AudioStreamCount { get; init; }

        /// <summary>How many on-demand videos the bouquet holds.</summary>
        public required int VideoOnDemandCount { get; init; }

        /// <summary>How many series the bouquet holds.</summary>
        public required int SeriesCount { get; init; }
    }
}
