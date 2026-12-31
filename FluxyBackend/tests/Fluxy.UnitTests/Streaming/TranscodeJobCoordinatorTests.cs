using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Vod.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class TranscodeJobCoordinatorTests : IDisposable
    {
        private readonly string _root;
        private readonly StreamOutputStore _output;
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        private readonly TranscodeJobCoordinator _coordinator;

        public TranscodeJobCoordinatorTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-transcode-coord-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            var options = new StreamingOptions { OutputRoot = _root };
            _output = new StreamOutputStore(options);
            _coordinator = new TranscodeJobCoordinator(
                _output,
                options,
                _time,
                NullLogger<TranscodeJobCoordinator>.Instance);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task OneRunningJobPerItemWhileUnrelatedItemsRunInParallel()
        {
            var item = Guid.NewGuid();
            var other = Guid.NewGuid();
            var first = _coordinator.TryStartVod(item, VodTranscodeFormat.Mp4);
            Assert.NotNull(first);
            Assert.Null(_coordinator.TryStartVod(item, VodTranscodeFormat.Avi));
            var independent = _coordinator.TryStartVod(other, VodTranscodeFormat.Mkv);
            Assert.NotNull(independent);
            _coordinator.Run(independent!, async token => await Task.Delay(Timeout.Infinite, token));

            var running = _coordinator.GetVodJob(item);
            Assert.NotNull(running);
            Assert.Equal(TranscodeJobState.Running, running!.State);
            Assert.Equal(VodTranscodeFormat.Mp4, running.Format);
            Assert.Null(running.FinishedAt);

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _coordinator.Run(first!, async _ =>
            {
                await gate.Task;
                first!.MarkSucceeded();
            });
            await Task.Yield();
            Assert.Equal(TranscodeJobState.Running, _coordinator.GetVodJob(item)!.State);

            gate.SetResult();
            await WaitUntilAsync(() => _coordinator.GetVodJob(item)!.State == TranscodeJobState.Succeeded);
            var succeeded = _coordinator.GetVodJob(item)!;
            Assert.Equal(TranscodeJobState.Succeeded, succeeded.State);
            Assert.NotNull(succeeded.FinishedAt);
            Assert.Null(succeeded.ErrorCode);

            var next = _coordinator.TryStartVod(item, VodTranscodeFormat.Flv);
            Assert.NotNull(next);
            next!.MarkFailed(Fluxy.Core.Vod.Utils.TranscodeJobErrorCodes.SourceChanged);
            Assert.Equal(TranscodeJobState.Failed, _coordinator.GetVodJob(item)!.State);
            Assert.Equal("source_changed", _coordinator.GetVodJob(item)!.ErrorCode);
            Assert.False(string.IsNullOrWhiteSpace(_coordinator.GetVodJob(item)!.Message));

            await _coordinator.StopAsync(CancellationToken.None);
            await WaitUntilAsync(() => independent!.IsCompleted);
        }

        [Fact]
        public async Task CancellationOnShutdownMarksTheJobCancelled()
        {
            var item = Guid.NewGuid();
            var handle = _coordinator.TryStartEpisode(item, VodTranscodeFormat.Mp4)!;
            _coordinator.Run(handle, async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
            });

            await _coordinator.StopAsync(CancellationToken.None);

            var job = _coordinator.GetEpisodeJob(item);
            Assert.NotNull(job);
            Assert.Equal(TranscodeJobState.Failed, job!.State);
            Assert.Equal("cancelled", job.ErrorCode);
        }

        [Fact]
        public async Task StartupDeletesStaleTranscodeTempDirectories()
        {
            var stale = _output.TranscodeRunDirectory(Guid.NewGuid());
            Directory.CreateDirectory(stale);
            File.WriteAllText(Path.Combine(stale, "source.bin"), "stale");

            await _coordinator.StartAsync(CancellationToken.None);

            Assert.False(Directory.Exists(stale));
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var i = 0; i < 200; i++)
            {
                if (condition())
                {
                    return;
                }

                await Task.Delay(10);
            }

            Assert.Fail("Condition was not reached.");
        }
    }
}
