using System.Net;
using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Security.Models;
using Fluxy.Core.Security.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.DataAccess.Infrastructure.Firewall
{
    /// <summary>
    /// Host firewall adapter for Linux iptables/ip6tables with the dedicated
    /// <c>FLUXY_PUBLIC_BAN</c> chain.
    /// </summary>
    /// <remarks>
    /// Requires root/<c>CAP_NET_ADMIN</c>. Failures throw so the application firewall service can
    /// log, meter and retry them; a container without those privileges therefore keeps database
    /// blocking and reports the observable failure.
    /// </remarks>
    internal sealed class LinuxFirewallBlocker : IFirewallBlocker
    {
        private readonly ILogger<LinuxFirewallBlocker> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="LinuxFirewallBlocker"/> class.
        /// </summary>
        /// <param name="logger">Logger failures are reported to.</param>
        public LinuxFirewallBlocker(ILogger<LinuxFirewallBlocker> logger)
        {
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task EnsureManagedScopeAsync(CancellationToken cancellationToken = default)
        {
            // Both families are ensured: reconciliation lists both chains and an input jump may
            // have been removed even when the chain's block rules still match.
            await EnsureChainAndJumpAsync(IPAddress.Any, cancellationToken);
            await EnsureChainAndJumpAsync(IPAddress.IPv6Any, cancellationToken);
        }

        /// <inheritdoc />
        public async Task AddAsync(string address, CancellationToken cancellationToken = default)
        {
            var (parsed, canonical) = Parse(address);

            await EnsureChainAndJumpAsync(parsed, cancellationToken);

            var check = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxCheckRule(parsed, canonical),
                cancellationToken);

            if (check.ExitCode == 0)
            {
                return;
            }

            var add = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxAddRule(parsed, canonical),
                cancellationToken);

            EnsureSucceeded(add, "add", canonical);
        }

        /// <inheritdoc />
        public async Task RemoveAsync(string address, CancellationToken cancellationToken = default)
        {
            var (parsed, canonical) = Parse(address);

            var check = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxCheckRule(parsed, canonical),
                cancellationToken);

            if (check.ExitCode != 0)
            {
                // The rule is already absent; removal is idempotent.
                return;
            }

            var remove = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxRemoveRule(parsed, canonical),
                cancellationToken);

            EnsureSucceeded(remove, "remove", canonical);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<string>> ListManagedAsync(
            CancellationToken cancellationToken = default)
        {
            var output = new System.Text.StringBuilder();

            foreach (var family in new[] { IPAddress.Any, IPAddress.IPv6Any })
            {
                var list = await FirewallProcessRunner.RunAsync(
                    FirewallRuleCommands.LinuxListRules(family),
                    cancellationToken);

                if (list.ExitCode != 0)
                {
                    if (IsMissingChain(list.StandardError))
                    {
                        continue;
                    }

                    throw Failure(list, "list");
                }

                output.AppendLine(list.StandardOutput);
            }

            return FirewallRuleCommands.ParseLinuxManagedAddresses(output.ToString());
        }

        private async Task EnsureChainAndJumpAsync(
            IPAddress address,
            CancellationToken cancellationToken)
        {
            var create = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxCreateChain(address),
                cancellationToken);

            if (create.ExitCode != 0 && !IsExistingChain(create.StandardError))
            {
                throw Failure(create, "create chain");
            }

            var checkJump = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxCheckJump(address),
                cancellationToken);

            if (checkJump.ExitCode == 0)
            {
                return;
            }

            var insert = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.LinuxInsertJump(address),
                cancellationToken);

            EnsureSucceeded(insert, "insert INPUT jump", address.ToString());
        }

        private static (IPAddress Parsed, string Canonical) Parse(string address)
        {
            if (!FirewallRuleCommands.TryCanonicalizeAddress(address, out var canonical, out var parsed)
                || parsed is null)
            {
                throw new ArgumentException("A firewall rule needs a valid IPv4 or IPv6 literal.", nameof(address));
            }

            return (parsed, canonical);
        }

        private void EnsureSucceeded(FirewallProcessResult result, string operation, string address)
        {
            if (result.ExitCode == 0)
            {
                return;
            }

            _logger.LogError(
                "iptables could not {Operation} the public ban rule for {Address}: {Error}",
                operation,
                address,
                result.StandardError.Trim());

            throw Failure(result, operation);
        }

        private static bool IsExistingChain(string error)
            => error.Contains("Chain already exists", StringComparison.OrdinalIgnoreCase)
                || error.Contains("File exists", StringComparison.OrdinalIgnoreCase);

        private static bool IsMissingChain(string error)
            => error.Contains("No chain", StringComparison.OrdinalIgnoreCase)
                || error.Contains("does not exist", StringComparison.OrdinalIgnoreCase);

        private static InvalidOperationException Failure(FirewallProcessResult result, string operation)
            => new($"iptables failed to {operation} a public ban rule (exit {result.ExitCode}): {result.StandardError.Trim()}");
    }
}
