using Fluxy.Core.Persistence.Base;
using Fluxy.Core.Portal.Models;

namespace Fluxy.DataAccess.Entities
{
    /// <summary>Database representation of one per-MAC portal device settings row.</summary>
    public sealed class PortalDeviceSettingsEntity : AuditableEntity
    {
        /// <summary>Initializes a new row for insertion.</summary>
        public PortalDeviceSettingsEntity()
        {
        }

        /// <summary>Canonical MAG MAC, <c>XX:XX:XX:XX:XX:XX</c>.</summary>
        public string Mac { get; set; } = string.Empty;

        /// <summary>Stored volume 0..100, or null.</summary>
        public int? Volume { get; set; }

        /// <summary>Stored locale, at most 35 characters, or null.</summary>
        public string? Locale { get; set; }

        /// <summary>Stored device parental PIN, at most 64 characters, or null.</summary>
        public string? ParentPassword { get; set; }

        /// <summary>Stored settings-profile JSON object text, or null.</summary>
        public string? SettingsProfileJson { get; set; }

        /// <summary>Builds the business model out of this row.</summary>
        public PortalDeviceSettings ToModel() => new()
        {
            Id = Id,
            Mac = Mac,
            Volume = Volume,
            Locale = Locale,
            ParentPassword = ParentPassword,
            SettingsProfileJson = SettingsProfileJson,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt
        };
    }
}
