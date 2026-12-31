using Fluxy.Core.Archive.Enums;

namespace Fluxy.Core.Archive.Models
{
    /// <summary>
    /// One row of the durable archive index: a committed archive media file and the interval it
    /// covers, with an active row carrying a null end while the file is still being appended.
    /// </summary>
    public sealed record ArchiveRecording
    {
        /// <summary>Identifier of the recording row and file base name.</summary>
        public required Guid Id { get; init; }

        /// <summary>Stream the recording belongs to.</summary>
        public required Guid StreamId { get; init; }

        /// <summary>Actual start instant of the first committed chunk.</summary>
        public required DateTimeOffset StartedAt { get; init; }

        /// <summary>Actual end instant of the last committed chunk, or null while active.</summary>
        public DateTimeOffset? EndedAt { get; init; }

        /// <summary>Committed media bytes indexed for this recording.</summary>
        public required long SizeBytes { get; init; }

        /// <summary>Whether the file was split by EPG programme or hourly fallback.</summary>
        public required ArchiveRecordingKind Kind { get; init; }

        /// <summary>Guide programme identifier snapshot, or null.</summary>
        public Guid? ProgrammeEpgDataId { get; init; }

        /// <summary>Guide programme title snapshot, or null.</summary>
        public string? ProgrammeTitle { get; init; }

        /// <summary>Guide programme start snapshot, or null.</summary>
        public DateTimeOffset? ProgrammeStart { get; init; }

        /// <summary>Guide programme end snapshot, or null.</summary>
        public DateTimeOffset? ProgrammeEnd { get; init; }

        /// <summary>Guide source identifier snapshot, or null.</summary>
        public Guid? EpgSourceId { get; init; }

        /// <summary>Guide channel key snapshot, or null.</summary>
        public string? EpgChannelKey { get; init; }

        /// <summary>When the row was created.</summary>
        public DateTimeOffset CreatedAt { get; init; }

        /// <summary>When the row was last updated.</summary>
        public DateTimeOffset UpdatedAt { get; init; }
    }
}
