namespace Fluxy.Core.Portal.Models
{
    /// <summary>
    /// Per-MAC portal device preferences stored beside the subscription rows: volume, locale,
    /// device parental PIN and the opaque settings-profile JSON object.
    /// </summary>
    /// <remarks>
    /// The parental PIN is a low-security device PIN used only for portal compatibility; it is
    /// returned only to a valid token/MAC owner and is never logged.
    /// </remarks>
    public sealed record PortalDeviceSettings
    {
        /// <summary>Identifier of the row.</summary>
        public required Guid Id { get; init; }

        /// <summary>Canonical MAG MAC the settings belong to.</summary>
        public required string Mac { get; init; }

        /// <summary>Stored volume 0..100, or null when never set.</summary>
        public int? Volume { get; init; }

        /// <summary>Stored locale, at most 35 characters, or null.</summary>
        public string? Locale { get; init; }

        /// <summary>Stored device parental PIN, at most 64 characters, or null.</summary>
        public string? ParentPassword { get; init; }

        /// <summary>Stored settings profile JSON object text, or null (reads as empty object).</summary>
        public string? SettingsProfileJson { get; init; }

        /// <summary>Creation timestamp of the row.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>Last modification timestamp of the row.</summary>
        public required DateTimeOffset UpdatedAt { get; init; }
    }
}
