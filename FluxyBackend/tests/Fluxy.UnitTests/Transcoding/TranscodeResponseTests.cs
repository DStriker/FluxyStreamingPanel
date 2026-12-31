using Fluxy.Core.Series.Outcomes;
using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Utils;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Outcomes;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Utils;

namespace Fluxy.UnitTests.Transcoding
{
    public sealed class TranscodeContractTests
    {
        [Fact]
        public void VodTranscodeOutcomeCarriesStartedAndInProgressActions()
        {
            Assert.True(Enum.IsDefined(VodTranscodeAction.Started));
            Assert.True(Enum.IsDefined(VodTranscodeAction.InProgress));

            var started = new VodTranscodeOutcome
            {
                Action = VodTranscodeAction.Started,
                Format = VodTranscodeFormat.Mp4
            };
            var progress = new EpisodeTranscodeOutcome
            {
                Action = VodTranscodeAction.InProgress,
                Format = VodTranscodeFormat.Mkv
            };

            Assert.Equal(VodTranscodeAction.Started, started.Action);
            Assert.Equal(VodTranscodeAction.InProgress, progress.Action);
        }

        [Fact]
        public void JobSnapshotCarriesRunningSucceededAndFailedStates()
        {
            var started = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var finished = started.AddSeconds(5);

            var running = new VodTranscodeJob
            {
                State = TranscodeJobState.Running,
                Format = VodTranscodeFormat.Mp4,
                StartedAt = started
            };
            Assert.Equal(TranscodeJobState.Running, running.State);
            Assert.Null(running.FinishedAt);

            var failed = new VodTranscodeJob
            {
                State = TranscodeJobState.Failed,
                Format = VodTranscodeFormat.Flv,
                StartedAt = started,
                FinishedAt = finished,
                ErrorCode = TranscodeJobErrorCodes.SourceChanged,
                Message = TranscodeJobErrorCodes.MessageFor(TranscodeJobErrorCodes.SourceChanged)
            };
            Assert.Equal(TranscodeJobState.Failed, failed.State);
            Assert.Equal("source_changed", failed.ErrorCode);
            Assert.Equal(TranscodeJobErrorCodes.SourceChangedMessage, failed.Message);

            var succeeded = new VodTranscodeJob
            {
                State = TranscodeJobState.Succeeded,
                Format = VodTranscodeFormat.Avi,
                StartedAt = started,
                FinishedAt = finished
            };
            Assert.Equal(TranscodeJobState.Succeeded, succeeded.State);
            Assert.Null(succeeded.ErrorCode);
        }

        [Theory]
        [InlineData("source_unavailable")]
        [InlineData("transcode_failed")]
        [InlineData("source_changed")]
        [InlineData("ffmpeg_unavailable")]
        [InlineData("cancelled")]
        public void EverySafeErrorCodeHasAGenericMessage(string code)
        {
            Assert.False(string.IsNullOrWhiteSpace(TranscodeJobErrorCodes.MessageFor(code)));
        }

        [Fact]
        public async Task NullArchiveHookIsANoOp()
        {
            var hook = new Fluxy.Application.Streaming.Services.NullArchiveRecordingHook();
            await hook.OnStreamStartedAsync(new Fluxy.Core.Streaming.Models.StreamArchiveContext
            {
                StreamId = Guid.NewGuid(),
                Pid = 1,
                Source = "https://cdn.example/a.ts",
                OutputDirectory = "/tmp/x"
            }, TestContext.Current.CancellationToken);
            await hook.OnStreamStoppedAsync(Guid.NewGuid(), "stopped", TestContext.Current.CancellationToken);
        }
    }
}
