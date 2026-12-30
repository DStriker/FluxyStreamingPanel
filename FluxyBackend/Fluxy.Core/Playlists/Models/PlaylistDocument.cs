using Fluxy.Core.Playlists.Enums;

namespace Fluxy.Core.Playlists.Models
{
    /// <summary>
    /// The ordered, host-independent content of one playlist request.
    /// </summary>
    /// <remarks>
    /// The document is built per request and carries everything whose change affects the
    /// rendered output, so its fingerprint keys the cache: a visible name, order, category,
    /// logo, EPG pair or the configured Enigma2 bouquet name changes the fingerprint immediately.
    /// </remarks>
    public sealed record PlaylistDocument
    {
        /// <summary>Stored playlist identifier the document was built for.</summary>
        public required string PlaylistId { get; init; }

        /// <summary>Canonical lower-case catalog slug of the requested format.</summary>
        public required string Slug { get; init; }

        /// <summary>Stream type the request asked for, after the default was applied.</summary>
        public required PlaylistStreamType RequestedStreamType { get; init; }

        /// <summary>Configured Enigma2 bouquet name from the settings snapshot.</summary>
        public required string Enigma2BouquetName { get; init; }

        /// <summary>Entries in their final emission order.</summary>
        public required IReadOnlyList<PlaylistEntry> Entries { get; init; }
    }
}
