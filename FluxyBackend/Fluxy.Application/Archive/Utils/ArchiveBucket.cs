using Fluxy.Core.Archive.Enums;

namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// One resolved archive bucket: the identity a recording file is split by and the programme
    /// metadata snapshot written on the row.
    /// </summary>
    public sealed record ArchiveBucket
    {
        /// <summary>Splitting rule of the bucket.</summary>
        public required ArchiveRecordingKind Kind { get; init; }

        /// <summary>Opaque bucket key compared to detect a boundary.</summary>
        public required string Key { get; init; }

        /// <summary>Guide programme identifier snapshot, or null for hourly.</summary>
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
    }
}
