using Fluxy.Core.Streaming.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Hosted periodic archive retention and orphan sweeper; a sweep also runs once at startup
    /// from the archive recovery hosted service.
    /// </summary>
    public sealed class ArchiveRetentionSweeper : BackgroundService
    {
        private readonly ArchiveRetentionService _retention;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<ArchiveRetentionSweeper> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRetentionSweeper"/> class.
        /// </summary>
        public ArchiveRetentionSweeper(
            ArchiveRetentionService retention,
            StreamingOptions options,
            TimeProvider time,
            ILogger<ArchiveRetentionSweeper> logger)
        {
            _retention = retention;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>Runs one sweep immediately; public so a test can drive it deterministically.</summary>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        public Task SweepAsync(CancellationToken cancellationToken = default)
            => _retention.RunSweepAsync(startup: false, cancellationToken);

        /// <inheritdoc />
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var interval = TimeSpan.FromSeconds(Math.Max(1, _options.ArchiveRetentionSweepSeconds));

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
                        "An archive retention sweeper tick failed ({ErrorType}).",
                        exception.GetType().Name);
                }
            }
        }
    }
}
