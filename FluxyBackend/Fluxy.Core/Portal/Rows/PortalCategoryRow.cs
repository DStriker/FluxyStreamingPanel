namespace Fluxy.Core.Portal.Rows
{
    /// <summary>Projection of one content category as the portal lists it.</summary>
    public sealed record PortalCategoryRow
    {
        /// <summary>Category identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Category display name.</summary>
        public required string Name { get; init; }
    }
}
