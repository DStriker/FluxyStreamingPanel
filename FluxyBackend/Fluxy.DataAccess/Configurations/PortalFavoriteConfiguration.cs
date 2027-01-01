using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Subscriptions.Utils;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fluxy.DataAccess.Configurations
{
    /// <summary>Maps <see cref="PortalFavoriteEntity"/> to the <c>portal_favorites</c> table.</summary>
    public sealed class PortalFavoriteConfiguration : IEntityTypeConfiguration<PortalFavoriteEntity>
    {
        /// <summary>Table name.</summary>
        public const string TableName = "portal_favorites";

        /// <summary>Unique index over (mac, content_kind, content_id).</summary>
        public const string UniqueIndexName = "IX_portal_favorites_mac_kind_content";

        /// <summary>Lookup index over (mac, content_kind).</summary>
        public const string LookupIndexName = "IX_portal_favorites_mac_kind";

        /// <inheritdoc />
        public void Configure(EntityTypeBuilder<PortalFavoriteEntity> builder)
        {
            builder.ToTable(TableName);

            builder.HasKey(row => row.Id);
            builder.Property(row => row.Id).HasColumnName("id");

            builder.Property(row => row.Mac)
                .HasColumnName("mac")
                .HasMaxLength(SubscriptionLimits.MacLength)
                .IsRequired();

            builder.Property(row => row.ContentKind)
                .HasColumnName("content_kind")
                .HasConversion<short>()
                .IsRequired();

            builder.Property(row => row.ContentId)
                .HasColumnName("content_id")
                .IsRequired();

            builder.Property(nameof(Fluxy.Core.Persistence.Base.AuditableEntity.CreatedAt))
                .HasColumnName("created_at");
            builder.Property(nameof(Fluxy.Core.Persistence.Base.AuditableEntity.UpdatedAt))
                .HasColumnName("updated_at");

            builder.HasIndex(row => new { row.Mac, row.ContentKind, row.ContentId })
                .IsUnique()
                .HasDatabaseName(UniqueIndexName);
            builder.HasIndex(row => new { row.Mac, row.ContentKind })
                .HasDatabaseName(LookupIndexName);
        }
    }
}
