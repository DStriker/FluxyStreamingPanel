using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Periodically removes idle or cancelled HLS sessions, unregisters their relay tokens and
    /// completes their connection rows idempotently.
    /// </summary>
    public sealed class HlsSessionSweeper : BackgroundService
    {
        private readonly IHlsSessionRegistry _sessions;
        private readonly IActiveRelayRegistry _registry;
        private readonly IServiceScopeFactory _scopes;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<HlsSessionSweeper> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="HlsSessionSweeper"/> class.
        /// </summary>
        public HlsSessionSweeper(
            IHlsSessionRegistry sessions,
            IActiveRelayRegistry registry,
            IServiceScopeFactory scopes,
            StreamingOptions options,
            TimeProvider time,
            ILogger<HlsSessionSweeper> logger)
        {
            _sessions = sessions;
            _registry = registry;
            _scopes = scopes;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>Runs one sweep immediately; public so a test can drive it deterministically.</summary>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        public async Task SweepAsync(CancellationToken cancellationToken = default)
        {
            var expired = _sessions.TakeExpired(
                _time.GetUtcNow(),
                TimeSpan.FromSeconds(Math.Max(1, _options.HlsSessionIdleSeconds)));

            if (expired.Count == 0)
            {
                return;
            }

            await using var scope = _scopes.CreateAsyncScope();
            var connections = scope.ServiceProvider.GetRequiredService<IRelayConnectionService>();

            foreach (var connectionId in expired)
            {
                _registry.Unregister(connectionId);

                try
                {
                    await connections.CompleteAsync(connectionId, cancellationToken);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Ending an idle HLS connection row {ConnectionId} failed ({ErrorType}).",
                        connectionId,
                        exception.GetType().Name);
                }
            }
        }

        /// <inheritdoc />
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var interval = TimeSpan.FromSeconds(Math.Max(1, _options.HlsSweepSeconds));

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(interval, _time, stoppingToken);
                    await SweepAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        "An HLS session sweeper tick failed ({ErrorType}).",
                        exception.GetType().Name);
                }
            }
        }
    }
}
