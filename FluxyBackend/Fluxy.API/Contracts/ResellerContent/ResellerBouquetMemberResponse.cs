namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One content item as the reseller bouquet view names it.</summary>
    public sealed record ResellerBouquetMemberResponse
    {
        /// <summary>Identifier of the content item, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name of the content item.</summary>
        public required string Name { get; init; }

        /// <summary>Identifier of the category, as text.</summary>
        public required string CategoryId { get; init; }

        /// <summary>Display name of the category.</summary>
        public required string CategoryName { get; init; }
    }
}
