using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.PublicAccess.Services
{
    /// <summary>
    /// Periodic hosted service that sweeps expired automatic bans and reconciles the host firewall.
    /// </summary>
    /// <remarks>
    /// It runs one reconciliation at startup and then once per
    /// <see cref="PublicApiOptions.FirewallMaintenanceSeconds"/>. Like the other schedulers it is
    /// inert in the <c>Testing</c> environment, so an integration host never touches a host
    /// firewall; tests call <see cref="IPublicApiFirewallService.ReconcileAsync"/> directly. Each
    /// scope is created per sweep because the repositories are scoped. Nothing escapes the loop.
    /// </remarks>
    public sealed class PublicApiFirewallReconciler : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IOptions<PublicApiOptions> _options;
        private readonly IHostEnvironment _environment;
        private readonly TimeProvider _time;
        private readonly ILogger<PublicApiFirewallReconciler> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiFirewallReconciler"/> class.
        /// </summary>
        /// <param name="scopes">Scope factory used to resolve the scoped firewall service.</param>
        /// <param name="options">Maintenance interval configuration.</param>
        /// <param name="environment">Environment that makes the job a no-op under test.</param>
        /// <param name="time">Clock the delay is measured with.</param>
        /// <param name="logger">Logger sweep failures are reported to.</param>
        public PublicApiFirewallReconciler(
            IServiceScopeFactory scopes,
            IOptions<PublicApiOptions> options,
            IHostEnvironment environment,
            TimeProvider time,
            ILogger<PublicApiFirewallReconciler> logger)
        {
            _scopes = scopes;
            _options = options;
            _environment = environment;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (_environment.IsEnvironment("Testing"))
            {
                _logger.LogInformation(
                    "The public-API firewall reconciler is inert in the Testing environment.");

                return;
            }

            var interval = TimeSpan.FromSeconds(
                Math.Max(1, _options.Value.FirewallMaintenanceSeconds));

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);

                    await Task.Delay(interval, _time, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    // Logged and swallowed: an exception here would stop the host, and the next
                    // sweep is the recovery.
                    _logger.LogError(exception, "A public-API firewall reconciliation sweep failed.");
                }
            }
        }

        /// <summary>One sweep: opens a scope and reconciles the firewall.</summary>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        public async Task RunOnceAsync(CancellationToken cancellationToken = default)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var firewall = scope.ServiceProvider.GetRequiredService<IPublicApiFirewallService>();

            await firewall.ReconcileAsync(cancellationToken);
        }
    }
}
