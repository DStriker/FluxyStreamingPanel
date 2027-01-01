using Fluxy.Core.Persistence.Base;
using Fluxy.Core.Portal.Enums;

namespace Fluxy.DataAccess.Entities
{
    /// <summary>Database representation of one per-MAC portal favorite row.</summary>
    public sealed class PortalFavoriteEntity : AuditableEntity
    {
        /// <summary>Initializes a new row for insertion.</summary>
        public PortalFavoriteEntity()
        {
        }

        /// <summary>Canonical MAG MAC, <c>XX:XX:XX:XX:XX:XX</c>.</summary>
        public string Mac { get; set; } = string.Empty;

        /// <summary>Content family, stored as <c>smallint</c>.</summary>
        public PortalFavoriteKind ContentKind { get; set; }

        /// <summary>Identifier of the favorited content item.</summary>
        public Guid ContentId { get; set; }
    }
}
