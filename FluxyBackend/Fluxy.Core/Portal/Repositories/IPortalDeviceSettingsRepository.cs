using Fluxy.Core.Portal.Models;

namespace Fluxy.Core.Portal.Repositories
{
    /// <summary>
    /// Per-MAC portal device settings persistence with merge-upsert semantics.
    /// </summary>
    public interface IPortalDeviceSettingsRepository
    {
        /// <summary>Reads the settings row for a MAC, or null when none exists.</summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalDeviceSettings?> GetByMacAsync(
            string mac,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically upserts this MAC's settings row: absent (null) fields keep their stored
        /// value on an existing row, and provided fields replace it. Concurrent first writes for
        /// one MAC merge instead of raising a unique violation.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="volume">New volume, or null to keep.</param>
        /// <param name="locale">New locale, or null to keep.</param>
        /// <param name="parentPassword">New parental PIN, or null to keep.</param>
        /// <param name="settingsProfileJson">New settings-profile JSON, or null to keep.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task UpsertAsync(
            string mac,
            int? volume,
            string? locale,
            string? parentPassword,
            string? settingsProfileJson,
            CancellationToken cancellationToken = default);
    }
}
