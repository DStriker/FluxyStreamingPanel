using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Utils;
using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Security.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// Reconciles the host firewall's managed IP blocks with the active IP blacklist rows.
    /// </summary>
    /// <remarks>
    /// The desired set is every active IP blacklist row (manual CRUD and automatic bans); the
    /// managed set is the Fluxy-scoped host rules. Missing rules are added and stale rules are
    /// removed. Each firewall failure is logged and metered and retried on the next sweep; the
    /// database state is never rolled back and the guard keeps blocking from the database.
    /// </remarks>
    public sealed class PublicApiFirewallService : IPublicApiFirewallService
    {
        private readonly IBlacklistEntryRepository _entries;
        private readonly IFirewallBlocker _blocker;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiFirewallService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiFirewallService"/> class.
        /// </summary>
        /// <param name="entries">Blacklist repository the desired set is read from.</param>
        /// <param name="blocker">Host firewall adapter.</param>
        /// <param name="time">Clock expired rows are compared against.</param>
        /// <param name="logger">Logger firewall failures are reported to.</param>
        public PublicApiFirewallService(
            IBlacklistEntryRepository entries,
            IFirewallBlocker blocker,
            TimeProvider time,
            ILogger<PublicApiFirewallService> logger)
        {
            _entries = entries;
            _blocker = blocker;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task ReconcileAsync(CancellationToken cancellationToken = default)
        {
            var now = _time.GetUtcNow();

            try
            {
                await _entries.RemoveExpiredAsync(now, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Expired rows are already excluded from the desired set below, so cleanup failure
                // does not stop reconciliation; it is observable and retried next cycle.
                _logger.LogWarning(
                    exception,
                    "Expired automatic blacklist entries could not be removed during firewall reconciliation.");
                PublicApiMetrics.FirewallFailures.Add(1);
            }

            IReadOnlyList<string> desired;

            try
            {
                var active = await _entries.ListActiveIpEntriesAsync(now, cancellationToken);
                desired = active
                    .Select(entry => FirewallRuleCommands.TryCanonicalizeAddress(entry.Value, out var canonical, out _)
                        ? canonical
                        : null)
                    .Where(canonical => canonical is not null)
                    .Cast<string>()
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "The active IP blacklist could not be read, so the host firewall is left as it is.");
                PublicApiMetrics.FirewallFailures.Add(1);

                return;
            }

            IReadOnlyList<string> managed;

            try
            {
                // Repair the managed chain/INPUT jump before diffing, so a removed jump does not
                // leave matching block rules unreachable.
                await _blocker.EnsureManagedScopeAsync(cancellationToken);
                managed = await _blocker.ListManagedAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Without a readable managed set, neither add nor remove is safe.
                _logger.LogError(
                    exception,
                    "The managed host firewall scope/rules could not be read or ensured; reconciliation " +
                    "is skipped this cycle.");
                PublicApiMetrics.FirewallFailures.Add(1);

                return;
            }

            var desiredSet = desired.ToHashSet(StringComparer.Ordinal);
            var managedSet = managed
                .Select(address => FirewallRuleCommands.TryCanonicalizeAddress(address, out var canonical, out _)
                    ? canonical
                    : address)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var address in desiredSet.Where(address => !managedSet.Contains(address)))
            {
                try
                {
                    await _blocker.AddAsync(address, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "The host firewall rule for banned address {Address} could not be added; the " +
                        "database ban stays active and the next reconciliation retries.",
                        address);
                    PublicApiMetrics.FirewallFailures.Add(1);
                }
            }

            foreach (var address in managedSet.Where(address => !desiredSet.Contains(address)))
            {
                try
                {
                    await _blocker.RemoveAsync(address, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "The stale host firewall rule for {Address} could not be removed; the next " +
                        "reconciliation retries.",
                        address);
                    PublicApiMetrics.FirewallFailures.Add(1);
                }
            }
        }
    }
}
