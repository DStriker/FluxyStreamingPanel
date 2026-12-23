namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>Every bouquet in the order the installation arranged them.</summary>
    public sealed record ClientBouquetListResponse
    {
        /// <summary>Every bouquet, lowest position first.</summary>
        public required IReadOnlyList<ClientBouquetItemResponse> Items { get; init; }
    }
}
