using Fluxy.Core.Content.Enums;
using Fluxy.Core.Playlists.Enums;

namespace Fluxy.Core.Playlists.Models
{
    /// <summary>
    /// One consolidated playlist format the public download endpoint can render.
    /// </summary>
    /// <remarks>
    /// The descriptor is the catalog row: the stable wire slug that appears in the request path
    /// and the attachment filename, the display name the panel UI mirrors, the capability family
    /// that gates its availability, the content kinds it emits, the file extension and the exact
    /// media type of a successful response.
    /// </remarks>
    public sealed record PlaylistFormatDescriptor
    {
        /// <summary>Stable lower-case wire slug; the canonical value used in filenames.</summary>
        public required string Slug { get; init; }

        /// <summary>Human-readable display name of the format.</summary>
        public required string DisplayName { get; init; }

        /// <summary>Capability family the format is gated by.</summary>
        public required PlaylistFormatFamily Family { get; init; }

        /// <summary>Content kinds the format emits.</summary>
        public required IReadOnlyList<ContentType> ContentKinds { get; init; }

        /// <summary>File extension of the attachment, including the leading dot.</summary>
        public required string Extension { get; init; }

        /// <summary>Exact response media type including <c>charset=utf-8</c>.</summary>
        public required string MediaType { get; init; }
    }
}
