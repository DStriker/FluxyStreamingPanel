using Fluxy.Core.Streams.Enums;

namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one visible running video stream, before the service resolves its XMLTV
    /// channel id.
    /// </summary>
    public sealed record PlayerApiVideoStreamRow
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Icon address, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Category identifier.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Configured guide source, or null.</summary>
        public Guid? EpgSourceId { get; init; }

        /// <summary>Configured channel key, or null.</summary>
        public string? EpgChannelKey { get; init; }

        /// <summary>Days of archive kept.</summary>
        public required int ArchiveDays { get; init; }

        /// <summary>Creation timestamp from the audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>Kind of stream, which decides the public wire name and HLS eligibility.</summary>
        public required VideoStreamType Type { get; init; }
    }
}
