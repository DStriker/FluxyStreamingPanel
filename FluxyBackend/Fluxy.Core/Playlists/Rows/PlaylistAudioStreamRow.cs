using Fluxy.Core.Streams.Enums;

namespace Fluxy.Core.Playlists.Rows
{
    /// <summary>
    /// One running audio stream of one effective bouquet, shaped for the playlist document.
    /// </summary>
    public sealed record PlaylistAudioStreamRow
    {
        /// <summary>Bouquet the membership belongs to.</summary>
        public required Guid BouquetId { get; init; }

        /// <summary>Identifier of the stream.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name of the stream.</summary>
        public required string Name { get; init; }

        /// <summary>Display name of the category the stream is filed under.</summary>
        public required string CategoryName { get; init; }

        /// <summary>Public logo URL, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Stored Enigma2 service reference, or null.</summary>
        public string? Enigma2Sid { get; init; }

        /// <summary>Kind of stream, which decides the effective stream type.</summary>
        public required AudioStreamType Type { get; init; }

        /// <summary>First source URL in position order, or null when the stream has none.</summary>
        public string? FirstSource { get; init; }
    }
}
