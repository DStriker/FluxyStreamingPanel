using System.Collections.Concurrent;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Models;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Utils;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Single-node in-memory coordinator of asynchronous transcode jobs: one running job per
    /// item, latest job snapshot per item, shutdown cancellation and stale temp cleanup.
    /// </summary>
    /// <remarks>
    /// No job table exists. The snapshot lives for the process lifetime and carries only safe
    /// fields. Unrelated items may run in parallel; a second request for the same item is
    /// refused by the atomic per-item guard.
    /// </remarks>
    public sealed class TranscodeJobCoordinator : IHostedService
    {
        private readonly StreamOutputStore _output;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<TranscodeJobCoordinator> _logger;
        private readonly ConcurrentDictionary<string, TranscodeJobHandle> _running = new();
        private readonly ConcurrentDictionary<string, VodTranscodeJob> _latest = new();
        private readonly ConcurrentDictionary<Task, byte> _tasks = new();
        private readonly CancellationTokenSource _shutdown = new();
        private readonly object _sync = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="TranscodeJobCoordinator"/> class.
        /// </summary>
        public TranscodeJobCoordinator(
            StreamOutputStore output,
            StreamingOptions options,
            TimeProvider time,
            ILogger<TranscodeJobCoordinator> logger)
        {
            _output = output;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>Internal key for one VOD item.</summary>
        /// <param name="vodId">Item identifier.</param>
        public static string VodKey(Guid vodId) => $"vod:{vodId:N}";

        /// <summary>Internal key for one episode.</summary>
        /// <param name="episodeId">Episode identifier.</param>
        public static string EpisodeKey(Guid episodeId) => $"episode:{episodeId:N}";

        /// <summary>Atomically starts one job for a VOD item, or null when one is running.</summary>
        /// <param name="vodId">Item identifier.</param>
        /// <param name="format">Requested format.</param>
        public TranscodeJobHandle? TryStartVod(Guid vodId, VodTranscodeFormat format)
            => TryStart(VodKey(vodId), format);

        /// <summary>Atomically starts one job for an episode, or null when one is running.</summary>
        /// <param name="episodeId">Episode identifier.</param>
        /// <param name="format">Requested format.</param>
        public TranscodeJobHandle? TryStartEpisode(Guid episodeId, VodTranscodeFormat format)
            => TryStart(EpisodeKey(episodeId), format);

        /// <summary>Latest snapshot for one VOD item, or null.</summary>
        /// <param name="vodId">Item identifier.</param>
        public VodTranscodeJob? GetVodJob(Guid vodId)
            => _latest.TryGetValue(VodKey(vodId), out var job) ? job : null;

        /// <summary>Latest snapshot for one episode, or null.</summary>
        /// <param name="episodeId">Episode identifier.</param>
        public VodTranscodeJob? GetEpisodeJob(Guid episodeId)
            => _latest.TryGetValue(EpisodeKey(episodeId), out var job) ? job : null;

        /// <summary>Runs a job's background work and guarantees a terminal snapshot.</summary>
        /// <param name="handle">Job handle from a successful start.</param>
        /// <param name="work">Background work receiving the job token.</param>
        public void Run(TranscodeJobHandle handle, Func<CancellationToken, Task> work)
        {
            var task = Task.Run(
                async () =>
                {
                    try
                    {
                        await work(handle.Token);

                        if (!handle.IsCompleted)
                        {
                            handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                        }
                    }
                    catch (OperationCanceledException) when (handle.Token.IsCancellationRequested)
                    {
                        handle.MarkFailed(TranscodeJobErrorCodes.Cancelled);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(
                            "Transcode job {Key} failed ({ErrorType}).",
                            handle.Key,
                            exception.GetType().Name);
                        handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    }
                },
                CancellationToken.None);

            _tasks[task] = 0;
            _ = task.ContinueWith(
                completed => _tasks.TryRemove(completed, out _),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <inheritdoc />
        public Task StartAsync(CancellationToken cancellationToken)
        {
            _output.CleanTranscodeTemps();
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            try
            {
                _shutdown.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            foreach (var handle in _running.Values)
            {
                handle.Cancel();
            }

            var pending = _tasks.Keys.ToArray();

            if (pending.Length == 0)
            {
                return;
            }

            var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.StopGraceSeconds) + 2);

            try
            {
                await Task.WhenAny(
                    Task.WhenAll(pending),
                    Task.Delay(timeout));
            }
            catch (Exception exception) when (exception is OperationCanceledException)
            {
            }
        }

        internal void Complete(TranscodeJobHandle handle, bool succeeded, string? errorCode)
        {
            var finishedAt = _time.GetUtcNow();
            var snapshot = new VodTranscodeJob
            {
                State = succeeded ? TranscodeJobState.Succeeded : TranscodeJobState.Failed,
                Format = handle.Format,
                StartedAt = handle.StartedAt,
                FinishedAt = finishedAt,
                ErrorCode = succeeded ? null : errorCode,
                Message = succeeded ? null : TranscodeJobErrorCodes.MessageFor(errorCode ?? TranscodeJobErrorCodes.TranscodeFailed)
            };

            lock (_sync)
            {
                _latest[handle.Key] = snapshot;
                _running.TryRemove(handle.Key, out _);
            }
        }

        private TranscodeJobHandle? TryStart(string key, VodTranscodeFormat format)
        {
            var startedAt = _time.GetUtcNow();
            var handle = new TranscodeJobHandle(this, key, format, startedAt, _shutdown.Token);

            lock (_sync)
            {
                if (_running.ContainsKey(key))
                {
                    handle.Cancel();
                    return null;
                }

                _latest[key] = new VodTranscodeJob
                {
                    State = TranscodeJobState.Running,
                    Format = format,
                    StartedAt = startedAt
                };
                _running[key] = handle;
            }

            return handle;
        }
    }
}
