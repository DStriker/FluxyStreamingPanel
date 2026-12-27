using Fluxy.Core.Epg.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.Epg.Services
{
    /// <summary>
    /// Drives the scheduled guide refresh on the configured tick interval.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Concrete, with no Core contract.</b> Nothing calls a hosted service: the host starts
    /// it, and the only surface it has is the one it shares with every background job. The sweep
    /// behind it is the singleton <see cref="EpgRefreshService"/>, so a test can observe or call
    /// the same operation without the scheduler.
    /// </para>
    /// <para>
    /// <b>It is inert in two ways.</b> The <c>Testing</c> environment returns before the loop, so
    /// an integration host never runs a refresh or opens a scope. And <c>Epg:Enabled</c> false
    /// skips every tick before resolving anything.
    /// </para>
    /// <para>
    /// <b>Nothing escapes the loop.</b> An exception thrown out of <c>ExecuteAsync</c> stops the
    /// host in .NET 6 and later, so each tick is wrapped: a listing or sweep failure is logged
    /// and the next tick is the recovery. Ticks are sequential - a slow refresh holds the loop
    /// on its own tick, so a second one cannot overlap it.
    /// </para>
    /// </remarks>
    public sealed class EpgScheduler : BackgroundService
    {
        private readonly TimeProvider _time;
        private readonly EpgRefreshService _refreshes;
        private readonly IOptions<EpgOptions> _options;
        private readonly IHostEnvironment _environment;
        private readonly ILogger<EpgScheduler> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgScheduler"/> class.
        /// </summary>
        /// <param name="time">Clock the delay and due decisions are measured with.</param>
        /// <param name="refreshes">The sweep one enabled tick runs.</param>
        /// <param name="options">Schedule and enabled switch.</param>
        /// <param name="environment">Environment that makes the job a no-op under test.</param>
        /// <param name="logger">Logger every tick failure is reported to.</param>
        public EpgScheduler(
            TimeProvider time,
            EpgRefreshService refreshes,
            IOptions<EpgOptions> options,
            IHostEnvironment environment,
            ILogger<EpgScheduler> logger)
        {
            _time = time;
            _refreshes = refreshes;
            _options = options;
            _environment = environment;
            _logger = logger;
        }

        /// <inheritdoc />
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (_environment.IsEnvironment("Testing"))
            {
                _logger.LogInformation(
                    "The EPG scheduler is inert in the Testing environment.");

                return;
            }

            var interval = TimeSpan.FromSeconds(Math.Max(1, _options.Value.TickSeconds));

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await DelayAsync(interval, stoppingToken);
                    await TickAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    // Logged and swallowed on purpose: an exception here would stop the host, and
                    // the next tick is the recovery.
                    _logger.LogError(exception, "An EPG scheduler tick failed.");
                }
            }
        }

        /// <summary>One tick: runs the sweep only while the operator's switch is on.</summary>
        private async Task TickAsync(CancellationToken cancellationToken)
        {
            if (!_options.Value.Enabled)
            {
                return;
            }

            await _refreshes.RefreshDueAsync(cancellationToken);
        }

        /// <summary>
        /// Waits one interval through the injected clock, so a test can advance time instead of
        /// sleeping.
        /// </summary>
        private Task DelayAsync(TimeSpan interval, CancellationToken cancellationToken)
            => Task.Delay(interval, _time, cancellationToken);
    }
}
