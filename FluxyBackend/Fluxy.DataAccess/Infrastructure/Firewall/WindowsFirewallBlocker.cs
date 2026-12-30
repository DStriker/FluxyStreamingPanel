using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Security.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.DataAccess.Infrastructure.Firewall
{
    /// <summary>
    /// Host firewall adapter for Windows using PowerShell <c>NetFirewall</c> cmdlets scoped to
    /// the managed <c>Fluxy Public Ban (</c> DisplayName prefix.
    /// </summary>
    /// <remarks>
    /// Requires administrator rights. Every script is a constant and the validated address is
    /// passed in <c>FLUXY_BAN_IP</c>, never interpolated into a shell string. Failures throw so the
    /// application firewall service can log, meter and retry them.
    /// </remarks>
    internal sealed class WindowsFirewallBlocker : IFirewallBlocker
    {
        private readonly ILogger<WindowsFirewallBlocker> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="WindowsFirewallBlocker"/> class.
        /// </summary>
        /// <param name="logger">Logger failures are reported to.</param>
        public WindowsFirewallBlocker(ILogger<WindowsFirewallBlocker> logger)
        {
            _logger = logger;
        }

        /// <inheritdoc />
        public Task EnsureManagedScopeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Windows rules are individual and self-contained; there is no chain or jump.
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task AddAsync(string address, CancellationToken cancellationToken = default)
        {
            var canonical = Canonical(address);

            var result = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.WindowsAddRule(canonical),
                cancellationToken);

            EnsureSucceeded(result, "add", canonical);
        }

        /// <inheritdoc />
        public async Task RemoveAsync(string address, CancellationToken cancellationToken = default)
        {
            var canonical = Canonical(address);

            var result = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.WindowsRemoveRule(canonical),
                cancellationToken);

            EnsureSucceeded(result, "remove", canonical);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<string>> ListManagedAsync(
            CancellationToken cancellationToken = default)
        {
            var result = await FirewallProcessRunner.RunAsync(
                FirewallRuleCommands.WindowsListRules(),
                cancellationToken);

            EnsureSucceeded(result, "list", null);

            return FirewallRuleCommands.ParseWindowsManagedAddresses(result.StandardOutput);
        }

        private static string Canonical(string address)
        {
            if (!FirewallRuleCommands.TryCanonicalizeAddress(address, out var canonical, out _))
            {
                throw new ArgumentException("A firewall rule needs a valid IPv4 or IPv6 literal.", nameof(address));
            }

            return canonical;
        }

        private void EnsureSucceeded(
            FirewallProcessResult result,
            string operation,
            string? address)
        {
            if (result.ExitCode == 0)
            {
                return;
            }

            _logger.LogError(
                "PowerShell firewall cmdlets could not {Operation} the public ban rule for {Address}: {Error}",
                operation,
                address ?? "(all managed rules)",
                result.StandardError.Trim());

            throw new InvalidOperationException(
                $"PowerShell firewall cmdlets failed to {operation} a public ban rule " +
                $"(exit {result.ExitCode}): {result.StandardError.Trim()}");
        }
    }
}
