namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one visible content category.
    /// </summary>
    public sealed record PlayerApiCategoryRow
    {
        /// <summary>Category identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }
    }
}
