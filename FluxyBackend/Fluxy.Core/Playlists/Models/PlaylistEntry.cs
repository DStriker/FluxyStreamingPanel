using Fluxy.Core.Playlists.Enums;

namespace Fluxy.Core.Playlists.Models
{
    /// <summary>
    /// One ordered record inside a rendered playlist document, with a host-independent link.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The entry carries only public, output-affecting facts: no source URL, restream setting,
    /// active source, transcoding/server reference or secret ever reaches this model. The
    /// renderer prefixes <see cref="RelativeLinkPath"/> with the request's base URL, which keeps
    /// the document itself independent of the host the playlist was requested through.
    /// </para>
    /// <para>
    /// <see cref="StreamType"/> is the effective stream type of a video or audio link (the D22
    /// fallback applied); it is null for on-demand video and episode entries, whose links carry
    /// no stream-type segment.
    /// </para>
    /// </remarks>
    public sealed record PlaylistEntry
    {
        /// <summary>Which content kind the entry was rendered from.</summary>
        public required PlaylistEntryKind Kind { get; init; }

        /// <summary>Identifier of the emitted content record (stream, VOD item or episode).</summary>
        public required Guid ContentId { get; init; }

        /// <summary>Display name, normalized for rendering.</summary>
        public required string Name { get; init; }

        /// <summary>Category name used as the group, normalized for rendering.</summary>
        public required string Category { get; init; }

        /// <summary>Public logo or poster URL, or null when the content carries none.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>
        /// Resolved XMLTV channel id for a video stream with a configured EPG pair, or null for
        /// every other item.
        /// </summary>
        public string? EpgChannelId { get; init; }

        /// <summary>Stored Enigma2 service reference of a stream, or null.</summary>
        public string? Enigma2Sid { get; init; }

        /// <summary>Effective stream type of a stream link, or null for a VOD/episode link.</summary>
        public PlaylistStreamType? StreamType { get; init; }

        /// <summary>Host-independent public link path, starting with a slash.</summary>
        public required string RelativeLinkPath { get; init; }

        /// <summary>Season number of an episode entry, or null for every other kind.</summary>
        public int? SeasonNumber { get; init; }

        /// <summary>Episode number of an episode entry, or null for every other kind.</summary>
        public int? EpisodeNumber { get; init; }
    }
}
