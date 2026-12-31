using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Persistence.Base;

namespace Fluxy.DataAccess.Entities
{
    /// <summary>
    /// Database representation of one archive recording index row. It is mutable and has no
    /// behaviour beyond mapping to <see cref="ArchiveRecording"/>.
    /// </summary>
    public sealed class ArchiveRecordingEntity : AuditableEntity
    {
        /// <summary>
        /// Initializes a new row whose identifier is generated on the client.
        /// </summary>
        public ArchiveRecordingEntity()
        {
        }

        /// <summary>
        /// Initializes a row carrying the identifier supplied by the composer or recovery.
        /// </summary>
        /// <param name="id">Identifier of the recording row and its derived file name.</param>
        public ArchiveRecordingEntity(Guid id)
            : base(id, default, default)
        {
        }

        /// <summary>Stream the recording belongs to.</summary>
        public Guid StreamId { get; set; }

        /// <summary>Actual start instant of the first committed chunk.</summary>
        public DateTimeOffset StartedAt { get; set; }

        /// <summary>Actual end instant of the last committed chunk, or null while active.</summary>
        public DateTimeOffset? EndedAt { get; set; }

        /// <summary>Committed media byte total.</summary>
        public long SizeBytes { get; set; }

        /// <summary>Splitting rule the file was written under.</summary>
        public ArchiveRecordingKind Kind { get; set; }

        /// <summary>Guide programme identifier snapshot, or null.</summary>
        public Guid? ProgrammeEpgDataId { get; set; }

        /// <summary>Guide programme title snapshot, or null.</summary>
        public string? ProgrammeTitle { get; set; }

        /// <summary>Guide programme start snapshot, or null.</summary>
        public DateTimeOffset? ProgrammeStart { get; set; }

        /// <summary>Guide programme end snapshot, or null.</summary>
        public DateTimeOffset? ProgrammeEnd { get; set; }

        /// <summary>Guide source identifier snapshot, or null.</summary>
        public Guid? EpgSourceId { get; set; }

        /// <summary>Guide channel key snapshot, or null.</summary>
        public string? EpgChannelKey { get; set; }

        /// <summary>Builds the business model out of this row.</summary>
        public ArchiveRecording ToModel() => new()
        {
            Id = Id,
            StreamId = StreamId,
            StartedAt = StartedAt,
            EndedAt = EndedAt,
            SizeBytes = SizeBytes,
            Kind = Kind,
            ProgrammeEpgDataId = ProgrammeEpgDataId,
            ProgrammeTitle = ProgrammeTitle,
            ProgrammeStart = ProgrammeStart,
            ProgrammeEnd = ProgrammeEnd,
            EpgSourceId = EpgSourceId,
            EpgChannelKey = EpgChannelKey,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt
        };

        /// <summary>Copies the mutable business fields from the model.</summary>
        public void FromModel(ArchiveRecording model)
        {
            StreamId = model.StreamId;
            StartedAt = model.StartedAt;
            EndedAt = model.EndedAt;
            SizeBytes = model.SizeBytes;
            Kind = model.Kind;
            ProgrammeEpgDataId = model.ProgrammeEpgDataId;
            ProgrammeTitle = model.ProgrammeTitle;
            ProgrammeStart = model.ProgrammeStart;
            ProgrammeEnd = model.ProgrammeEnd;
            EpgSourceId = model.EpgSourceId;
            EpgChannelKey = model.EpgChannelKey;
        }
    }
}
