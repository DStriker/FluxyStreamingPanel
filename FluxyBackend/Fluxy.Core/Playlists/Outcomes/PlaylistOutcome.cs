using Fluxy.Core.Requests.Enums;

namespace Fluxy.Core.Playlists.Outcomes
{
    /// <summary>
    /// How one public playlist request ended: a rendered body with its response headers, or a
    /// neutral refusal carrying the reason the failure recorder logs.
    /// </summary>
    /// <remarks>
    /// <see cref="FailureReason"/> is the append-only <see cref="ApiRequestFailureReason"/> the
    /// existing vocabulary already provides: an unknown slug or stream type is
    /// <see cref="ApiRequestFailureReason.UnknownId"/>; an unavailable capability family or a
    /// forbidden stream type is <see cref="ApiRequestFailureReason.AuthFailed"/>. No new reason
    /// member is introduced.
    /// </remarks>
    public sealed record PlaylistOutcome
    {
        /// <summary>Whether the playlist was rendered.</summary>
        public required bool Found { get; init; }

        /// <summary>Rendered playlist body when <see cref="Found"/> is true.</summary>
        public string? Body { get; init; }

        /// <summary>Catalog media type including charset when <see cref="Found"/> is true.</summary>
        public string? ContentType { get; init; }

        /// <summary>
        /// Attachment display filename when <see cref="Found"/> is true, keeping the configured
        /// service name (including non-ASCII names) in a filename-safe form.
        /// </summary>
        public string? FileName { get; init; }

        /// <summary>
        /// ASCII fallback attachment filename when <see cref="Found"/> is true, safe to quote in
        /// <c>filename="..."</c> beside the RFC 5987 <c>filename*=UTF-8''...</c> value.
        /// </summary>
        public string? AsciiFileName { get; init; }

        /// <summary>Failure reason recorded for a refused request, or null on success.</summary>
        public ApiRequestFailureReason? FailureReason { get; init; }
    }
}
