using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Persistence.Base;
using Fluxy.Core.Streams.Utils;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fluxy.DataAccess.Configurations
{
    /// <summary>
    /// Maps <see cref="ArchiveRecordingEntity"/> to the <c>archive_recordings</c> table.
    /// </summary>
    /// <remarks>
    /// The stream foreign key cascades: deleting a stream removes its index rows. The guide
    /// fields are snapshots with no foreign key to <c>epg_data</c> or <c>epg_sources</c>, so a
    /// guide refresh can never rewrite or delete archive history. Two compound indexes answer the
    /// coverage/retention probes.
    /// </remarks>
    public sealed class ArchiveRecordingConfiguration : IEntityTypeConfiguration<ArchiveRecordingEntity>
    {
        /// <summary>Name of the table.</summary>
        public const string TableName = "archive_recordings";

        /// <inheritdoc />
        public void Configure(EntityTypeBuilder<ArchiveRecordingEntity> builder)
        {
            builder.ToTable(TableName);

            builder.HasKey(recording => recording.Id);
            builder.Property(recording => recording.Id)
                .HasColumnName("id");

            builder.Property(recording => recording.StreamId)
                .HasColumnName("stream_id")
                .IsRequired();

            builder.Property(recording => recording.StartedAt)
                .HasColumnName("started_at")
                .IsRequired();

            builder.Property(recording => recording.EndedAt)
                .HasColumnName("ended_at");

            builder.Property(recording => recording.SizeBytes)
                .HasColumnName("size_bytes")
                .IsRequired();

            builder.Property(recording => recording.Kind)
                .HasColumnName("kind")
                .HasConversion<short>()
                .IsRequired();

            builder.Property(recording => recording.ProgrammeEpgDataId)
                .HasColumnName("programme_epg_data_id");

            builder.Property(recording => recording.ProgrammeTitle)
                .HasColumnName("programme_title")
                .HasMaxLength(EpgDataLimits.TitleMaxLength);

            builder.Property(recording => recording.ProgrammeStart)
                .HasColumnName("programme_start");

            builder.Property(recording => recording.ProgrammeEnd)
                .HasColumnName("programme_end");

            builder.Property(recording => recording.EpgSourceId)
                .HasColumnName("epg_source_id");

            builder.Property(recording => recording.EpgChannelKey)
                .HasColumnName("epg_channel_key")
                .HasMaxLength(VideoStreamLimits.EpgChannelKeyMaxLength);

            builder.Property(nameof(AuditableEntity.CreatedAt))
                .HasColumnName("created_at");

            builder.Property(nameof(AuditableEntity.UpdatedAt))
                .HasColumnName("updated_at");

            builder.HasOne<VideoStreamEntity>()
                .WithMany()
                .HasForeignKey(recording => recording.StreamId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(recording => new { recording.StreamId, recording.StartedAt });
            builder.HasIndex(recording => new { recording.StreamId, recording.EndedAt });
        }
    }
}
