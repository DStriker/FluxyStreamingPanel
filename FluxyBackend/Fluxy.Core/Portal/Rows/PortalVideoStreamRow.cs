namespace Fluxy.Core.Portal.Rows
{
    /// <summary>
    /// Safe projection of one visible running video stream for the portal ITV lists. Carries no
    /// source/admin/private columns.
    /// </summary>
    public sealed record PortalVideoStreamRow
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Logo URL, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Category identifier.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Category display name.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Archive retention in days; zero means no archive.</summary>
        public required int ArchiveDays { get; init; }

        /// <summary>Guide source identifier, or null.</summary>
        public Guid? EpgSourceId { get; init; }

        /// <summary>Guide channel key, or null.</summary>
        public string? EpgChannelKey { get; init; }

        /// <summary>Creation timestamp.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
