using System.Net;
using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Archive
{
    /// <summary>
    /// Real-host archive recorder lifecycle over the fake process runner: start only after
    /// readiness for Running Permanent with ArchiveDays, ingest chunk compose/finalize on stop,
    /// and stop/restart/process-exit/teardown connection-kind cancellation matrix.
    /// </summary>
    public sealed class ArchiveRecordingLifecycleIntegrationTests : ArchiveIntegrationTestBase
    {
        public ArchiveRecordingLifecycleIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task RecorderStartsAfterReadinessPersistsPidAndStopFinalizesCommittedChunks()
        {
            var ct = TestContext.Current.CancellationToken;
            using var poll = WithComposerPoll();
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var bouquet = await CreateBouquetAsync("Archive B");
            var streamId = await CreateStreamingVideoAsync(
                "Archive Permanent",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await SetArchiveAsync(streamId, 7);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("SEG"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);

            var store = ArchiveStore;
            var ingest = store.IngestDirectory(streamId);
            var runner = Fixture.Factory.StreamRunner;
            await WaitUntilAsync(async () =>
            {
                var specIndex = runner.Started.FindIndex(spec =>
                    string.Equals(spec.OutputMarker, ingest, StringComparison.Ordinal));
                return specIndex >= 0 && (await ReadStreamAsync(streamId))!.ArchiveRecorderPid is not null;
            });

            var index = runner.Started.FindIndex(spec =>
                string.Equals(spec.OutputMarker, ingest, StringComparison.Ordinal));
            var archiveSpec = runner.Started[index];
            var archiveHandle = runner.Handles[index];
            var streamRow = (await ReadStreamAsync(streamId))!;
            Assert.Equal(archiveHandle.Pid, streamRow.ArchiveRecorderPid);
            Assert.NotEqual(archiveHandle.Pid, streamRow.ProcessPid);
            Assert.Equal(store.IngestDirectory(streamId), archiveSpec.WorkingDirectory);
            Assert.Equal(store.IngestDirectory(streamId), archiveSpec.OutputMarker);
            var expectedPlaylist = Path.Combine(
                Fixture.Factory.StreamingOutputDirectory,
                "streams",
                streamId.ToString("N"),
                "hls",
                "index.m3u8");
            Assert.Equal(expectedPlaylist, archiveSpec.Arguments[archiveSpec.Arguments.ToList().IndexOf("-i") + 1]);
            Assert.Contains("-segment_list", archiveSpec.Arguments);
            Assert.Contains("-c", archiveSpec.Arguments);
            Assert.DoesNotContain("https://cdn.example/live.ts", archiveSpec.Arguments);

            Directory.CreateDirectory(ingest);
            File.WriteAllBytes(Path.Combine(ingest, "chunk_000000.ts"), Encoding.ASCII.GetBytes("AAAA"));
            File.WriteAllBytes(Path.Combine(ingest, "chunk_000001.ts"), Encoding.ASCII.GetBytes("BBBB"));
            File.WriteAllText(
                Path.Combine(ingest, "segments.csv"),
                "chunk_000000.ts,0,2\nchunk_000001.ts,2,4\n");

            await WaitUntilAsync(async () =>
            {
                var rows = await ReadArchiveRowsAsync(streamId);
                return rows.Count == 1
                    && rows[0].EndedAt is null
                    && store.TryLoadValidRecording(
                        streamId,
                        rows[0].Id,
                        out _,
                        out var manifest,
                        out var total)
                    && manifest!.Chunks.Length == 1
                    && total == 4;
            });

            var active = Assert.Single(await ReadArchiveRowsAsync(streamId));
            Assert.True(store.TryLoadValidRecording(streamId, active.Id, out _, out var activeManifest, out var activeTotal));
            Assert.Single(activeManifest!.Chunks);
            Assert.Equal(4, activeTotal);
            Assert.Equal("AAAA", Encoding.ASCII.GetString(File.ReadAllBytes(store.RecordingPath(streamId, active.Id))));

            using (var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
            {
                await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
            }

            await WaitUntilAsync(async () =>
            {
                var rows = await ReadArchiveRowsAsync(streamId);
                return rows.Count == 1
                    && rows[0].EndedAt is not null
                    && store.TryLoadValidRecording(
                        streamId,
                        rows[0].Id,
                        out _,
                        out var manifest,
                        out var total)
                    && manifest!.Chunks.Length == 2
                    && total == 8
                    && !Directory.Exists(ingest)
                    && (await ReadStreamAsync(streamId))!.ArchiveRecorderPid is null;
            });

            var finalized = Assert.Single(await ReadArchiveRowsAsync(streamId));
            Assert.Equal(active.Id, finalized.Id);
            Assert.Equal(8, finalized.SizeBytes);
            Assert.Equal("AAAABBBB", Encoding.ASCII.GetString(File.ReadAllBytes(store.RecordingPath(streamId, finalized.Id))));
            Assert.True(store.TryLoadValidRecording(streamId, finalized.Id, out _, out var manifest, out var total));
            Assert.Equal(2, manifest!.Chunks.Length);
            Assert.Equal(8, total);
            Assert.False(Directory.Exists(ingest));
            Assert.True(archiveHandle.Terminated);
            Assert.Equal(0, await CountStreamProblemsAsync(streamId));
        }

        [Fact]
        public async Task ArchiveDaysZeroStartsNoRecorderAndRecordsNothing()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Archive off",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await SetArchiveAsync(streamId, 0);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("SEG"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);
            await Task.Delay(150, ct);

            var ingest = ArchiveStore.IngestDirectory(streamId);
            Assert.DoesNotContain(
                Fixture.Factory.StreamRunner.Started,
                spec => string.Equals(spec.OutputMarker, ingest, StringComparison.Ordinal));
            Assert.Null((await ReadStreamAsync(streamId))!.ArchiveRecorderPid);
            Assert.Empty(await ReadArchiveRowsAsync(streamId));
            Assert.Equal(0, await CountStreamProblemsAsync(streamId));

            using var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { });
            await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
        }

        [Fact]
        public async Task StopRestartProcessExitAndTeardownCancelTheRightConnectionKinds()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var bouquet = await CreateBouquetAsync("Matrix B");
            var streamId = await CreateStreamingVideoAsync(
                "Matrix Permanent",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("SEG"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);

            var videoRow = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.VideoStream, streamId);
            var timeshiftRow = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.Timeshift, streamId);

            using (var restarted = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/restart", new { }))
            {
                await AssertCodeAsync(restarted, HttpStatusCode.OK, "video_stream_restarted");
            }

            await WaitUntilAsync(async () => !await IsConnectionLiveAsync(videoRow));
            Assert.True(await IsConnectionLiveAsync(timeshiftRow));
            Assert.Equal(VideoStreamStatus.Running, (await ReadStreamAsync(streamId))!.Status);

            var stopVideo = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.VideoStream, streamId);
            using (var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
            {
                await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
            }

            await WaitUntilAsync(async () => !await IsConnectionLiveAsync(stopVideo) && !await IsConnectionLiveAsync(timeshiftRow));

            using (var startedAgain = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(startedAgain, HttpStatusCode.OK, "video_stream_started");
            }

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("SEG2"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);
            var exitVideo = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.VideoStream, streamId);
            var exitTimeshift = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.Timeshift, streamId);
            var lastStreamHandle = Fixture.Factory.StreamRunner.Handles[^1];

            lastStreamHandle.SignalExit(1);
            await WaitUntilAsync(async () =>
                (await ReadStreamAsync(streamId))!.ProcessPid is null && !await IsConnectionLiveAsync(exitVideo));
            Assert.True(await IsConnectionLiveAsync(exitTimeshift));

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<IVideoStreamService>();
                var deleted = await service.DeleteAsync(streamId, ct);
                Assert.Equal(Fluxy.Core.Streams.Enums.VideoStreamAction.Removed, deleted.Action);
            }

            await WaitUntilAsync(async () => !await IsConnectionLiveAsync(exitTimeshift));
            Assert.Null(await ReadStreamAsync(streamId));
        }
    }
}
