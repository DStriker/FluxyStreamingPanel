using System.Net;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Streaming
{
    public sealed class StreamSupervisionIntegrationTests : StreamingIntegrationTestBase
    {
        public StreamSupervisionIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task PermanentFailoverRecordsProblemsUpdatesActiveSourceAndRestartsFromNextSource()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Failover stream",
                VideoStreamType.Permanent,
                ["https://cdn.example/one.ts", "https://cdn.example/two.ts"],
                VideoStreamStatus.Stopped);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var first = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            Assert.Contains("https://cdn.example/one.ts", Fixture.Factory.StreamRunner.Started[0].Arguments);

            first.SignalExit(1);

            await WaitUntilAsync(async () =>
            {
                var row = await ReadStreamAsync(streamId);
                return Fixture.Factory.StreamRunner.Started.Count == 2
                    && row?.ProcessPid is { } pid
                    && pid != first.Pid;
            });

            var second = Fixture.Factory.StreamRunner.Handles[^1];
            Assert.Contains("https://cdn.example/two.ts", Fixture.Factory.StreamRunner.Started[1].Arguments);
            Assert.Equal(second.Pid, (await ReadStreamAsync(streamId))!.ProcessPid);
            Assert.Null((await ReadStreamAsync(streamId))!.ActiveSource);

            var problems = await ReadProblemMessagesAsync(streamId, ct);
            Assert.Contains("Permanent stream source failed.", problems);

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("AAA"));
            await WaitUntilAsync(async () =>
                (await ReadStreamAsync(streamId))!.ActiveSource == "https://cdn.example/two.ts");

            second.SignalExit(1);

            await WaitUntilAsync(async () =>
            {
                var row = await ReadStreamAsync(streamId);
                return row!.ProcessPid is null && row.ActiveSource is null;
            });

            var afterReady = await ReadProblemMessagesAsync(streamId, ct);
            Assert.Contains("Permanent stream process stopped unexpectedly.", afterReady);
            Assert.Equal(VideoStreamStatus.Running, (await ReadStreamAsync(streamId))!.Status);
        }

        [Fact]
        public async Task PermanentExhaustedPassRecordsNoSourceProblemAndBacksOffBeforeFirstSourceAgain()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Exhaust stream",
                VideoStreamType.Permanent,
                ["https://cdn.example/only.ts"],
                VideoStreamStatus.Stopped);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            handle.SignalExit(1);

            await WaitUntilAsync(async () =>
            {
                var problems = await ReadProblemMessagesAsync(streamId, ct);
                return problems.Contains("Permanent stream source failed.")
                    && problems.Contains("No permanent stream source is available.");
            });

            var row = (await ReadStreamAsync(streamId))!;
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.Single(Fixture.Factory.StreamRunner.Started);

            Fixture.Clock.Advance(TimeSpan.FromMilliseconds(2100));
            await WaitUntilAsync(() => Task.FromResult(Fixture.Factory.StreamRunner.Started.Count == 2));
            Assert.Equal(handle.Pid + 1, Fixture.Factory.StreamRunner.Handles[^1].Pid);
        }

        [Fact]
        public async Task PermanentWithNoUsableSourceStillStartsAndRecordsProblem()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "No source stream",
                VideoStreamType.Permanent,
                sources: [],
                status: VideoStreamStatus.Stopped);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            await WaitUntilAsync(async () =>
                (await ReadProblemMessagesAsync(streamId, ct)).Contains("No permanent stream source is available."));

            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);
            Assert.Empty(Fixture.Factory.StreamRunner.Started);
        }

        [Fact]
        public async Task PlaylistKindsRunOneLoopingConcatProcessInOrderWithoutActiveSource()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();

            var vodSecond = await CreateStreamingVodAsync("V2", VodType.Relay, "https://cdn.example/v2.mp4");
            var vodInactive = await CreateStreamingVodAsync("VOff", VodType.Relay, "https://cdn.example/off.mp4", VodStatus.Inactive);
            var vodFirst = await CreateStreamingVodAsync("V1", VodType.Relay, "https://cdn.example/v1.mp4");
            var vodStream = await CreateStreamingVideoAsync(
                "Vod playlist",
                VideoStreamType.VodPlaylist,
                [],
                VideoStreamStatus.Stopped,
                vodItems: [vodSecond, vodInactive, vodFirst]);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{vodStream}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var vodSpec = Assert.Single(Fixture.Factory.StreamRunner.Started);
            AssertConcatArguments(vodSpec.Arguments);
            using (var scope = Fixture.Factory.Services.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<StreamOutputStore>();
                var list = await File.ReadAllTextAsync(store.ConcatListPath(vodStream), ct);
                Assert.Equal(
                    "file 'https://cdn.example/v2.mp4'\nfile 'https://cdn.example/v1.mp4'\n",
                    list.Replace("\r\n", "\n"));
                Assert.NotNull(store.HlsDirectory(vodStream));
            }

            WriteFakeHlsPackage(vodStream, Encoding.UTF8.GetBytes("AAA"));
            await Task.Delay(150, ct);
            Assert.Null((await ReadStreamAsync(vodStream))!.ActiveSource);
            Assert.NotNull((await ReadStreamAsync(vodStream))!.ProcessPid);

            var firstFile = Path.Combine(Path.GetTempPath(), "fluxy-sup-a-" + Guid.NewGuid().ToString("N") + ".mp4");
            var secondFile = Path.Combine(Path.GetTempPath(), "fluxy-sup-b-" + Guid.NewGuid().ToString("N") + ".mp4");

            try
            {
                File.WriteAllBytes(firstFile, [1]);
                File.WriteAllBytes(secondFile, [2]);
                var fileStream = await CreateStreamingVideoAsync(
                    "File playlist",
                    VideoStreamType.FilePlaylist,
                    [],
                    VideoStreamStatus.Stopped,
                    files: [secondFile, "missing.mp4", "https://cdn.example/not-file", firstFile]);

                using (var started = await PostAdminJsonAsync($"/admin/video-streams/{fileStream}/start", new { }))
                {
                    await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
                }

                var fileSpec = Fixture.Factory.StreamRunner.Started[^1];
                AssertConcatArguments(fileSpec.Arguments);
                using var scope = Fixture.Factory.Services.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<StreamOutputStore>();
                var list = await File.ReadAllTextAsync(store.ConcatListPath(fileStream), ct);
                Assert.Contains($"file '{secondFile}'\n", list.Replace("\r\n", "\n"));
                Assert.Contains($"file '{firstFile}'\n", list.Replace("\r\n", "\n"));
                Assert.True(list.IndexOf(secondFile, StringComparison.Ordinal) < list.IndexOf(firstFile, StringComparison.Ordinal));
                Assert.DoesNotContain("missing.mp4", list);
                Assert.DoesNotContain("cdn.example", list);
            }
            finally
            {
                File.Delete(firstFile);
                File.Delete(secondFile);
            }

            var seriesId = await CreateStreamingSeriesAsync("Series order", SeriesStatus.Active);
            var e3 = await CreateStreamingEpisodeAsync(seriesId, 2, 1, "S2E1", EpisodeType.Relay, "https://cdn.example/s2e1.mp4");
            var inactive = await CreateStreamingEpisodeAsync(seriesId, 1, 3, "Off", EpisodeType.Relay, "https://cdn.example/off.mp4", EpisodeStatus.Inactive);
            var e2 = await CreateStreamingEpisodeAsync(seriesId, 1, 2, "S1E2", EpisodeType.Relay, "https://cdn.example/s1e2.mp4");
            var e1 = await CreateStreamingEpisodeAsync(seriesId, 1, 1, "S1E1", EpisodeType.Relay, "https://cdn.example/s1e1.mp4");
            _ = (e3, inactive, e2, e1);
            var seriesStream = await CreateStreamingVideoAsync(
                "Series playlist",
                VideoStreamType.OnlineSeries,
                [],
                VideoStreamStatus.Stopped,
                seriesId: seriesId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{seriesStream}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var seriesSpec = Fixture.Factory.StreamRunner.Started[^1];
            AssertConcatArguments(seriesSpec.Arguments);
            using (var scope = Fixture.Factory.Services.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<StreamOutputStore>();
                var list = await File.ReadAllTextAsync(store.ConcatListPath(seriesStream), ct);
                Assert.Equal(
                    "file 'https://cdn.example/s1e1.mp4'\n"
                    + "file 'https://cdn.example/s1e2.mp4'\n"
                    + "file 'https://cdn.example/s2e1.mp4'\n",
                    list.Replace("\r\n", "\n"));
            }
        }

        [Fact]
        public async Task PlaylistNoUsableSourceRecordsProblemAndUnexpectedExitRestartsSameList()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();

            var empty = await CreateStreamingVideoAsync(
                "Empty file playlist",
                VideoStreamType.FilePlaylist,
                [],
                VideoStreamStatus.Stopped,
                files: ["missing.mp4"]);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{empty}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            await WaitUntilAsync(async () =>
                (await ReadProblemMessagesAsync(empty, ct)).Contains("FilePlaylist stream has no usable source."));
            Assert.Null((await ReadStreamAsync(empty))!.ProcessPid);

            var vod = await CreateStreamingVodAsync("V1", VodType.Relay, "https://cdn.example/v1.mp4");
            var playlist = await CreateStreamingVideoAsync(
                "Restart vod playlist",
                VideoStreamType.VodPlaylist,
                [],
                VideoStreamStatus.Stopped,
                vodItems: [vod]);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{playlist}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var startedBefore = Fixture.Factory.StreamRunner.Started.Count;
            var handle = Fixture.Factory.StreamRunner.Handles[^1];
            handle.SignalExit(0);

            await WaitUntilAsync(async () =>
                (await ReadProblemMessagesAsync(playlist, ct)).Contains("VodPlaylist stream process stopped unexpectedly."));
            Assert.Single(await ReadProblemMessagesAsync(playlist, ct));
            Assert.Null((await ReadStreamAsync(playlist))!.ProcessPid);
            Assert.Null((await ReadStreamAsync(playlist))!.ActiveSource);

            Fixture.Clock.Advance(TimeSpan.FromMilliseconds(5100));
            await WaitUntilAsync(() => Task.FromResult(Fixture.Factory.StreamRunner.Started.Count == startedBefore + 1));
            Assert.Contains(
                "-stream_loop",
                Fixture.Factory.StreamRunner.Started[^1].Arguments);
        }

        [Fact]
        public async Task ArchiveSeamIsNoOpAndTimeshiftRemainsAbsent()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Archive metadata",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await ExecuteSqlAsync(
                "update video_streams set archive_days = 7, delay_minutes = 5 where id = @id",
                ct,
                ("@id", streamId));

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            using (var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
            {
                await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
            }

            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(7, row.ArchiveDays);
            Assert.Equal(5, row.DelayMinutes);
            Assert.Null(row.ProcessPid);
            Assert.Equal(VideoStreamStatus.Stopped, row.Status);

            Assert.Empty(Directory.EnumerateFiles(Fixture.Factory.StreamingOutputDirectory, "*", SearchOption.AllDirectories));
            Assert.DoesNotContain(
                Directory.EnumerateDirectories(Fixture.Factory.StreamingOutputDirectory, "*", SearchOption.AllDirectories),
                directory => directory.Contains("archive", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0, await CountStreamProblemsAsync(streamId));

            using var anonymous = Fixture.CreateClient();
            using var timeshift = await anonymous.GetAsync("/timeshift/anything", ct);
            Assert.Equal(HttpStatusCode.NotFound, timeshift.StatusCode);
        }

        private static void AssertConcatArguments(IReadOnlyList<string> args)
        {
            var index = args.ToList().IndexOf("-f");
            Assert.True(index >= 0);
            Assert.Equal("-f", args[index]);
            Assert.Equal("concat", args[index + 1]);
            Assert.Equal("-safe", args[index + 2]);
            Assert.Equal("0", args[index + 3]);
            Assert.Equal("-stream_loop", args[index + 4]);
            Assert.Equal("-1", args[index + 5]);
            Assert.Equal("-i", args[index + 6]);
        }

        private async Task<IReadOnlyList<string>> ReadProblemMessagesAsync(
            Guid streamId,
            CancellationToken cancellationToken)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select error_message from stream_problems where stream_id = @id order by created_at, id",
                connection);
            command.Parameters.AddWithValue("id", streamId);
            var messages = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                messages.Add(reader.GetString(0));
            }

            return messages;
        }
    }
}
