namespace Fluxy.Core.Portal.Models
{
    /// <summary>
    /// A portal favorite: one content identifier saved by one canonical MAC for one content kind.
    /// </summary>
    /// <remarks>
    /// Keyed by MAC rather than by subscription id, so a device's choices survive unrelated
    /// subscription edits. Uniqueness is <c>(mac, content_kind, content_id)</c> and there is no
    /// foreign key to content: a deleted item leaves an id that reads filter out.
    /// </remarks>
    public sealed record PortalFavorite
    {
        /// <summary>Identifier of the row.</summary>
        public required Guid Id { get; init; }

        /// <summary>Canonical MAG MAC, <c>XX:XX:XX:XX:XX:XX</c>.</summary>
        public required string Mac { get; init; }

        /// <summary>Which content family the favorite belongs to.</summary>
        public required Enums.PortalFavoriteKind Kind { get; init; }

        /// <summary>Identifier of the favorited content item.</summary>
        public required Guid ContentId { get; init; }

        /// <summary>Creation timestamp of the row.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>Last modification timestamp of the row.</summary>
        public required DateTimeOffset UpdatedAt { get; init; }
    }
}
