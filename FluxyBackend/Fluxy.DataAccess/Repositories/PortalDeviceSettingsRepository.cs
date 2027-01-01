using Fluxy.Core.Portal.Models;
using Fluxy.Core.Portal.Repositories;
using Fluxy.DataAccess.Context;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IPortalDeviceSettingsRepository"/>: merge-upsert
    /// semantics implemented as one atomic PostgreSQL <c>INSERT ... ON CONFLICT (mac) DO UPDATE</c>
    /// so concurrent first writes for one MAC cannot race into a unique violation.
    /// </summary>
    internal sealed class PortalDeviceSettingsRepository : IPortalDeviceSettingsRepository
    {
        private readonly FluxyDbContext _context;
        private readonly TimeProvider _time;

        /// <summary>Initializes a new instance of the <see cref="PortalDeviceSettingsRepository"/> class.</summary>
        /// <param name="context">Context the row is read from.</param>
        /// <param name="time">Clock the audit timestamps are read from.</param>
        public PortalDeviceSettingsRepository(FluxyDbContext context, TimeProvider time)
        {
            _context = context;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<PortalDeviceSettings?> GetByMacAsync(
            string mac,
            CancellationToken cancellationToken = default)
        {
            var row = await _context.PortalDeviceSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(entry => entry.Mac == mac, cancellationToken);

            return row?.ToModel();
        }

        /// <inheritdoc />
        public async Task UpsertAsync(
            string mac,
            int? volume,
            string? locale,
            string? parentPassword,
            string? settingsProfileJson,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = _time.GetUtcNow();

            // One atomic statement: absent (null) fields keep the stored value via COALESCE, while
            // provided fields replace it. A concurrent first write for a new MAC merges instead of
            // failing on IX_portal_device_settings_mac.
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO portal_device_settings (id, mac, volume, locale, parent_password, settings_profile, created_at, updated_at)
                VALUES ({Guid.NewGuid()}, {mac}, CAST({volume} AS smallint), {locale}, {parentPassword}, CAST({settingsProfileJson} AS jsonb), {now}, {now})
                ON CONFLICT (mac) DO UPDATE SET
                    volume = COALESCE(EXCLUDED.volume, portal_device_settings.volume),
                    locale = COALESCE(EXCLUDED.locale, portal_device_settings.locale),
                    parent_password = COALESCE(EXCLUDED.parent_password, portal_device_settings.parent_password),
                    settings_profile = COALESCE(EXCLUDED.settings_profile, portal_device_settings.settings_profile),
                    updated_at = EXCLUDED.updated_at
                """,
                cancellationToken);
        }
    }
}
