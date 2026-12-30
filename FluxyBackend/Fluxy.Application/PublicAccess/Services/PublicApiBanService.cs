using Fluxy.Application.Blacklists.Utils;
using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Application.Users.Utils;
using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Persistence.Utils;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.Security.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// Ensures the automatic twenty-four-hour IP ban for an address that exceeded the flood limit.
    /// </summary>
    /// <remarks>
    /// An active manual entry is preserved, an active automatic entry is left in place, and an
    /// expired automatic entry is refreshed to now + 24h. The repository's unique
    /// <c>(type, value)</c> index is matched exactly; a race on a concurrent insert retries the
    /// refresh by value. After the database commit the host firewall is reconciled; a firewall
    /// failure is logged and metered there without rolling back the database ban.
    /// </remarks>
    public sealed class PublicApiBanService : IPublicApiBanService
    {
        private const int BanHours = 24;

        private readonly IBlacklistEntryRepository _entries;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IPublicApiFirewallService _firewall;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiBanService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiBanService"/> class.
        /// </summary>
        /// <param name="entries">Blacklist repository the ban row lives in.</param>
        /// <param name="unitOfWork">Commits the ban write.</param>
        /// <param name="firewall">Host firewall reconciler.</param>
        /// <param name="time">Clock the ban expiry is computed from.</param>
        /// <param name="logger">Logger ban lifecycle decisions are reported to.</param>
        public PublicApiBanService(
            IBlacklistEntryRepository entries,
            IUnitOfWork unitOfWork,
            IPublicApiFirewallService firewall,
            TimeProvider time,
            ILogger<PublicApiBanService> logger)
        {
            _entries = entries;
            _unitOfWork = unitOfWork;
            _firewall = firewall;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task EnsureBanAsync(
            string clientAddress,
            CancellationToken cancellationToken = default)
        {
            if (!FirewallRuleCommands.TryCanonicalizeAddress(clientAddress, out var canonical, out _))
            {
                _logger.LogWarning(
                    "An automatic public-API ban could not be created because {ClientAddress} is not " +
                    "a valid IP literal.",
                    clientAddress);

                return;
            }

            var now = _time.GetUtcNow();
            var expiresAt = now.AddHours(BanHours);
            var entries = await _entries.ListIpEntriesAsync(cancellationToken);
            var existing = entries.FirstOrDefault(entry =>
                LoginGuardPolicy.AddressesEqual(entry.Value, canonical));

            if (existing is not null)
            {
                if (!existing.IsAuto || existing.ExpiresAt is null || existing.ExpiresAt > now)
                {
                    // An active manual or automatic ban already stands; preserve it.
                    return;
                }

                await RefreshAsync(existing.Id, existing.Value, expiresAt, cancellationToken);
                await _firewall.ReconcileAsync(cancellationToken);

                return;
            }

            await _entries.AddAsync(
                BlacklistType.Ip,
                new BlacklistEntryWrite
                {
                    Value = canonical,
                    Note = null,
                    ExpiresAt = expiresAt,
                    IsAuto = true
                },
                cancellationToken);

            if (await _unitOfWork.TrySaveAsync(cancellationToken) is { } failure)
            {
                if (!failure.IsConstraint(BlacklistEntryRules.TypeValueIndexName))
                {
                    throw failure;
                }

                // The ban row lost an insert race: refresh the existing automatic row by value
                // in one immediate statement, never re-saving the failed staged insert.
                await _entries.RefreshAutoExpiryByValueAsync(canonical, expiresAt, cancellationToken);
            }

            await _firewall.ReconcileAsync(cancellationToken);
        }

        private async Task RefreshAsync(
            Guid id,
            string value,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken)
        {
            if (await _entries.RefreshExpiryAsync(id, expiresAt, cancellationToken) is false)
            {
                await _entries.RefreshAutoExpiryByValueAsync(value, expiresAt, cancellationToken);

                return;
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }
}
