namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>
    /// What one bouquet holds of one content kind, as the reseller panel reads it.
    /// </summary>
    /// <remarks>
    /// Only the members are answered. The admin surface also answers what the bouquet does not
    /// hold; that catalogue-wide spill is deliberately absent on the reseller surface.
    /// </remarks>
    public sealed record ResellerBouquetContentResponse
    {
        /// <summary>What the bouquet holds of this kind, in the order it holds it.</summary>
        public required IReadOnlyList<ResellerBouquetMemberResponse> Members { get; init; }
    }
}
