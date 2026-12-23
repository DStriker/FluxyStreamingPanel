namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>Every bouquet, in the order an operator arranged them in.</summary>
    public sealed record ResellerBouquetListResponse
    {
        /// <summary>Every bouquet, lowest position first.</summary>
        public required IReadOnlyList<ResellerBouquetItemResponse> Items { get; init; }
    }
}
