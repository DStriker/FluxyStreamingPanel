namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>Every category of one kind of content, in the order an operator arranged them.</summary>
    /// <remarks>
    /// Deliberately a list and not a page: the categories are the section headings of a content
    /// grid and there is no pager over them.
    /// </remarks>
    public sealed record ResellerContentCategoryListResponse
    {
        /// <summary>Every category of the type, lowest position first.</summary>
        public required IReadOnlyList<ResellerContentCategoryItemResponse> Items { get; init; }
    }
}
