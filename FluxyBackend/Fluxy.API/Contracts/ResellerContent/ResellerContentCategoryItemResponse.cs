namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One category row as the reseller content surface answers it.</summary>
    public sealed record ResellerContentCategoryItemResponse
    {
        /// <summary>Identifier of the category, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>The kind of content this category files, as the enum member name.</summary>
        public required string ContentType { get; init; }

        /// <summary>Position among the categories of the same kind, lowest first.</summary>
        public required int SortOrder { get; init; }
    }
}
