using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Subscriptions.Utils;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fluxy.DataAccess.Configurations
{
    /// <summary>Maps <see cref="PortalDeviceSettingsEntity"/> to the <c>portal_device_settings</c> table.</summary>
    public sealed class PortalDeviceSettingsConfiguration : IEntityTypeConfiguration<PortalDeviceSettingsEntity>
    {
        /// <summary>Table name.</summary>
        public const string TableName = "portal_device_settings";

        /// <summary>Unique index on mac.</summary>
        public const string MacIndexName = "IX_portal_device_settings_mac";

        /// <summary>Check constraint keeping volume inside 0..100.</summary>
        public const string VolumeCheckName = "ck_portal_device_settings_volume";

        /// <inheritdoc />
        public void Configure(EntityTypeBuilder<PortalDeviceSettingsEntity> builder)
        {
            builder.ToTable(TableName, table =>
            {
                table.HasCheckConstraint(
                    VolumeCheckName,
                    "volume IS NULL OR volume BETWEEN " + PortalLimits.VolumeMin + " AND " + PortalLimits.VolumeMax);
            });

            builder.HasKey(row => row.Id);
            builder.Property(row => row.Id).HasColumnName("id");

            builder.Property(row => row.Mac)
                .HasColumnName("mac")
                .HasMaxLength(SubscriptionLimits.MacLength)
                .IsRequired();

            builder.Property(row => row.Volume)
                .HasColumnName("volume")
                .HasConversion<short?>()
                .HasColumnType("smallint");

            builder.Property(row => row.Locale)
                .HasColumnName("locale")
                .HasMaxLength(PortalLimits.LocaleMaxLength);

            builder.Property(row => row.ParentPassword)
                .HasColumnName("parent_password")
                .HasMaxLength(PortalLimits.ParentPasswordMaxLength);

            builder.Property(row => row.SettingsProfileJson)
                .HasColumnName("settings_profile")
                .HasColumnType("jsonb");

            builder.Property(nameof(Fluxy.Core.Persistence.Base.AuditableEntity.CreatedAt))
                .HasColumnName("created_at");
            builder.Property(nameof(Fluxy.Core.Persistence.Base.AuditableEntity.UpdatedAt))
                .HasColumnName("updated_at");

            builder.HasIndex(row => row.Mac)
                .IsUnique()
                .HasDatabaseName(MacIndexName);
        }
    }
}
