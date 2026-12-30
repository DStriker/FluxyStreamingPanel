namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One visible content category in a Player API category list.
    /// </summary>
    public sealed record PlayerApiCategoryItem
    {
        /// <summary>Category identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }
    }
}
