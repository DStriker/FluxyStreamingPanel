using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Streaming
{
    public sealed class StreamProcessLifecycleIntegrationTests : StreamingIntegrationTestBase
    {
        public StreamProcessLifecycleIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AdminStartPersistsPidIsIdempotentAndStopTearsDownProcessAndClients()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var bouquet = await CreateBouquetAsync("B");
            var streamId = await CreateStreamingVideoAsync(
                "Permanent life",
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

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var running = await ReadStreamAsync(streamId);
            Assert.NotNull(running);
            Assert.Equal(VideoStreamStatus.Running, running!.Status);
            Assert.Equal(handle.Pid, running.ProcessPid);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            Assert.Equal(1, startedCount);

            using (var again = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(again, HttpStatusCode.OK, "video_stream_started");
            }

            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
            Assert.Equal(handle.Pid, (await ReadStreamAsync(streamId))!.ProcessPid);
            Assert.False(handle.Terminated);

            WriteFakeHlsPackage(
                streamId,
                Encoding.UTF8.GetBytes("AAA"),
                Encoding.UTF8.GetBytes("BBB"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);

            using var response = await SendStreamAsync(
                $"/live/{playlist}/{streamId}/ts",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("video/mp2t", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Null(response.Content.Headers.ContentLength);
            Assert.False(response.Headers.Contains("Accept-Ranges"));

            var body = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[3];
            var filled = 0;

            while (filled < 3)
            {
                var read = await body.ReadAsync(buffer.AsMemory(filled, 3 - filled), ct);
                Assert.True(read > 0);
                filled += read;
            }

            Assert.Equal("BBB", Encoding.UTF8.GetString(buffer));
            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var open = Assert.Single(rows);
            Assert.Null(open.EndedAt);
            Assert.Equal(handle.Pid, open.BroadcastPid);

            using (var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
            {
                await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
            }

            await body.CopyToAsync(Stream.Null, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);

            var stoppedRow = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamStatus.Stopped, stoppedRow.Status);
            Assert.Null(stoppedRow.ProcessPid);
            Assert.Null(stoppedRow.ActiveSource);
            Assert.True(handle.Terminated);

            var ended = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.NotNull(ended.EndedAt);
            Assert.Equal(0, await CountStreamProblemsAsync(streamId));

            using (var afterStop = await SendStreamAsync(
                       $"/live/{playlist}/{streamId}/ts",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, afterStop.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(afterStop, ct));
            }
        }

        [Fact]
        public async Task AdminStartAndRestartWithoutFfmpegAnswer503WithNoPidAndNoProcess()
        {
            var ct = TestContext.Current.CancellationToken;
            Fixture.Factory.StreamRunner.Availability = FfmpegAvailability.Missing();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Permanent no ffmpeg",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);

            using (var start = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(start, HttpStatusCode.ServiceUnavailable, "video_stream_process_unavailable");
            }

            using (var restart = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/restart", new { }))
            {
                await AssertCodeAsync(restart, HttpStatusCode.ServiceUnavailable, "video_stream_process_unavailable");
            }

            Assert.Empty(Fixture.Factory.StreamRunner.Started);
            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamStatus.Stopped, row.Status);
            Assert.Null(row.ProcessPid);

            using (var stop = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
            {
                await AssertCodeAsync(stop, HttpStatusCode.OK, "video_stream_stopped");
            }

            Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(streamId))!.Status);
        }

        [Fact]
        public async Task BulkLifecycleReportsPerRowAndUnavailableIsPerRowFailure()
        {
            var ct = TestContext.Current.CancellationToken;
            Fixture.Factory.StreamRunner.Availability = FfmpegAvailability.Missing();
            await CreateAdminAndSignInAsync();
            var first = await CreateStreamingVideoAsync(
                "Bulk one",
                VideoStreamType.Permanent,
                ["https://cdn.example/one.ts"],
                VideoStreamStatus.Stopped);
            var second = await CreateStreamingVideoAsync(
                "Bulk two",
                VideoStreamType.Permanent,
                ["https://cdn.example/two.ts"],
                VideoStreamStatus.Stopped);

            using (var refused = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "start", ids = new[] { first, second } }))
            {
                Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
                using var body = await ReadJsonAsync(refused);
                Assert.Equal(0, body.RootElement.GetProperty("succeeded").GetInt32());
                Assert.Equal(2, body.RootElement.GetProperty("failed").GetInt32());
                Assert.All(
                    body.RootElement.GetProperty("items").EnumerateArray(),
                    item =>
                    {
                        Assert.False(item.GetProperty("ok").GetBoolean());
                        Assert.Equal("video_stream_process_unavailable", item.GetProperty("code").GetString());
                    });
            }

            Assert.Empty(Fixture.Factory.StreamRunner.Started);
            Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(first))!.Status);

            EnableFakeFfmpeg();

            using (var started = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "start", ids = new[] { first, second, first } }))
            {
                Assert.Equal(HttpStatusCode.OK, started.StatusCode);
                using var body = await ReadJsonAsync(started);
                Assert.Equal(2, body.RootElement.GetProperty("succeeded").GetInt32());
                Assert.Equal(0, body.RootElement.GetProperty("failed").GetInt32());
                Assert.All(
                    body.RootElement.GetProperty("items").EnumerateArray(),
                    item => Assert.Equal("video_stream_started", item.GetProperty("code").GetString()));
            }

            var firstPid = (await ReadStreamAsync(first))!.ProcessPid;
            var secondPid = (await ReadStreamAsync(second))!.ProcessPid;
            Assert.NotNull(firstPid);
            Assert.NotNull(secondPid);
            Assert.NotEqual(firstPid, secondPid);

            using (var restarted = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "restart", ids = new[] { first, second } }))
            {
                Assert.Equal(HttpStatusCode.OK, restarted.StatusCode);
                using var body = await ReadJsonAsync(restarted);
                Assert.Equal(2, body.RootElement.GetProperty("succeeded").GetInt32());
                Assert.All(
                    body.RootElement.GetProperty("items").EnumerateArray(),
                    item => Assert.Equal("video_stream_restarted", item.GetProperty("code").GetString()));
            }

            Assert.NotEqual(firstPid, (await ReadStreamAsync(first))!.ProcessPid);
            Assert.NotEqual(secondPid, (await ReadStreamAsync(second))!.ProcessPid);
            Assert.All(Fixture.Factory.StreamRunner.Handles.Take(2), handle => Assert.True(handle.Terminated));

            using (var stopped = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "stop", ids = new[] { first, second } }))
            {
                Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
                using var body = await ReadJsonAsync(stopped);
                Assert.Equal(2, body.RootElement.GetProperty("succeeded").GetInt32());
                Assert.All(
                    body.RootElement.GetProperty("items").EnumerateArray(),
                    item => Assert.Equal("video_stream_stopped", item.GetProperty("code").GetString()));
            }

            Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(first))!.Status);
            Assert.Null((await ReadStreamAsync(second))!.ProcessPid);
            Assert.All(Fixture.Factory.StreamRunner.Handles, handle => Assert.True(handle.Terminated));
        }

        [Fact]
        public async Task CreateAndPatchStatusStayRowOnlyForGeneratedStreams()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var categoryId = await CreateCategoryAsync(ContentType.VideoStream, "Row only");

            using (var created = await PostAdminJsonAsync(
                       "/admin/video-streams",
                       new
                       {
                           name = "Row only stream",
                           type = "permanent",
                           status = "Running",
                           categoryId,
                           sources = new[] { "https://cdn.example/live.ts" }
                       }))
            {
                await AssertCodeAsync(created, HttpStatusCode.Created, "video_stream_created");
                var id = Guid.Parse(created.Headers.Location!.ToString().Split('/')[^1]);

                var row = (await ReadStreamAsync(id))!;
                Assert.Equal(VideoStreamStatus.Running, row.Status);
                Assert.Null(row.ProcessPid);
                Assert.Empty(Fixture.Factory.StreamRunner.Started);

                using (var patched = await PatchJsonAsync(
                           $"/admin/video-streams/{id}",
                           new { status = "Stopped" },
                           await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(patched, HttpStatusCode.OK, "video_stream_updated");
                }

                Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(id))!.Status);

                using (var patchedRunning = await PatchJsonAsync(
                           $"/admin/video-streams/{id}",
                           new { status = "Running" },
                           await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(patchedRunning, HttpStatusCode.OK, "video_stream_updated");
                }

                Assert.Equal(VideoStreamStatus.Running, (await ReadStreamAsync(id))!.Status);
                Assert.Null((await ReadStreamAsync(id))!.ProcessPid);
                Assert.Empty(Fixture.Factory.StreamRunner.Started);

                var bouquet = await CreateBouquetAsync("Row only B");
                await SetBouquetContentAsync(bouquet, ContentType.VideoStream, id);
                var playlist = NewPlaylistId();
                var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

                using (WithOutputReadyTimeout(0))
                using (var served = await SendStreamAsync(
                           $"/live/{playlist}/{id}/ts",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.NotFound, served.StatusCode);
                    Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(served, ct));
                }

                var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
                Assert.NotNull(Assert.Single(rows).EndedAt);
            }
        }

        [Fact]
        public async Task StartupReconciliationKillsOnlyVerifiedRelaunchesRunningAndClearsStalePids()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var runningVerified = await CreateStreamingVideoAsync(
                "Verified running",
                VideoStreamType.Permanent,
                ["https://cdn.example/v.ts"],
                VideoStreamStatus.Running);
            var runningUnverified = await CreateStreamingVideoAsync(
                "Unverified running",
                VideoStreamType.Permanent,
                ["https://cdn.example/u.ts"],
                VideoStreamStatus.Running);
            var stoppedVerified = await CreateStreamingVideoAsync(
                "Verified stopped",
                VideoStreamType.Permanent,
                ["https://cdn.example/s.ts"],
                VideoStreamStatus.Stopped);
            var stoppedDead = await CreateStreamingVideoAsync(
                "Dead stopped",
                VideoStreamType.Permanent,
                ["https://cdn.example/d.ts"],
                VideoStreamStatus.Stopped);
            var onDemand = await CreateStreamingVideoAsync(
                "OnDemand pid",
                VideoStreamType.OnDemand,
                ["https://cdn.example/od.ts"],
                VideoStreamStatus.Stopped);

            await SetPidAsync(runningVerified, 1111);
            await SetPidAsync(runningUnverified, 2222);
            await SetPidAsync(stoppedVerified, 3333);
            await SetPidAsync(stoppedDead, 4444);
            await SetPidAsync(onDemand, 5555);

            var runner = Fixture.Factory.StreamRunner;
            runner.Inspections[1111] = ManagedProcessInspection.Verified(1111);
            runner.Inspections[2222] = ManagedProcessInspection.NotVerified(2222);
            runner.Inspections[3333] = ManagedProcessInspection.Verified(3333);
            runner.Inspections[4444] = ManagedProcessInspection.Missing(4444);

            var supervisor = Fixture.Factory.Services.GetRequiredService<StreamProcessSupervisor>();
            await supervisor.StartAsync(ct);

            Assert.Contains(runner.TerminatedVerified, item => item.Pid == 1111);
            Assert.Contains(runner.TerminatedVerified, item => item.Pid == 3333);
            Assert.DoesNotContain(runner.TerminateCalls, item => item.Pid == 2222);
            Assert.DoesNotContain(runner.TerminateCalls, item => item.Pid == 4444);
            Assert.DoesNotContain(runner.Inspected, item => item.Pid == 5555);

            Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(stoppedVerified))!.Status);
            Assert.Null((await ReadStreamAsync(stoppedVerified))!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(stoppedDead))!.Status);
            Assert.Null((await ReadStreamAsync(stoppedDead))!.ProcessPid);
            Assert.Null((await ReadStreamAsync(onDemand))!.ProcessPid);

            await WaitUntilAsync(async () =>
            {
                var verified = await ReadStreamAsync(runningVerified);
                var unverified = await ReadStreamAsync(runningUnverified);
                return verified?.ProcessPid is { } v && v != 1111
                    && unverified?.ProcessPid is { } u && u != 2222;
            });

            Assert.Equal(VideoStreamStatus.Running, (await ReadStreamAsync(runningUnverified))!.Status);
            Assert.Equal(2, runner.Started.Count);
            Assert.DoesNotContain(runner.Started, spec => spec.WorkingDirectory.Contains(stoppedVerified.ToString("N"), StringComparison.Ordinal));
        }

        [Fact]
        public async Task HostShutdownTerminatesChildrenKeepsDesiredStatusAndClearsPids()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Shutdown stream",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            Assert.NotNull((await ReadStreamAsync(streamId))!.ProcessPid);

            var supervisor = Fixture.Factory.Services.GetRequiredService<StreamProcessSupervisor>();
            await supervisor.StopAsync(ct);

            Assert.True(handle.Terminated);
            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.Null(row.ProcessPid);
        }

        [Fact]
        public async Task OnDemandAndRedirectKeepP3aRowStatusBehavior()
        {
            var ct = TestContext.Current.CancellationToken;
            Fixture.Factory.StreamRunner.Availability = FfmpegAvailability.Missing();
            await CreateAdminAndSignInAsync();

            foreach (var type in new[] { VideoStreamType.OnDemand, VideoStreamType.Redirect })
            {
                var streamId = await CreateStreamingVideoAsync(
                    "Row " + type,
                    type,
                    ["https://cdn.example/live.ts"],
                    VideoStreamStatus.Stopped);

                using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
                {
                    await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
                }

                Assert.Equal(VideoStreamStatus.Running, (await ReadStreamAsync(streamId))!.Status);
                Assert.Null((await ReadStreamAsync(streamId))!.ProcessPid);

                using (var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { }))
                {
                    await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
                }

                Assert.Equal(VideoStreamStatus.Stopped, (await ReadStreamAsync(streamId))!.Status);
            }

            Assert.Empty(Fixture.Factory.StreamRunner.Started);
        }

        [Fact]
        public async Task DeletingRunningGeneratedStreamTearsDownProcessEndsLiveRowsAndStopsRetrying()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Delete running",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;

            using (var deleted = await DeleteAsync(
                       $"/admin/video-streams/{streamId}",
                       await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(deleted, HttpStatusCode.OK, "video_stream_deleted");
            }

            Assert.True(handle.Terminated);
            Assert.Null(await ReadStreamAsync(streamId));
            var row = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.NotNull(row.EndedAt);

            await Task.Delay(150, ct);
            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
        }

        [Fact]
        public async Task PatchTypeChangeTearsDownRunningGeneratedStreamAndClearsPid()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Type change running",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;

            using (var patched = await PatchJsonAsync(
                       $"/admin/video-streams/{streamId}",
                       new { type = "ondemand" },
                       await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(patched, HttpStatusCode.OK, "video_stream_updated");
            }

            Assert.True(handle.Terminated);
            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamType.OnDemand, row.Type);
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);

            var live = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.NotNull(live.EndedAt);

            await Task.Delay(150, ct);
            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
        }

        [Fact]
        public async Task BulkDeleteAndChangeTypeTearDownRunningGeneratedStreams()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var first = await CreateStreamingVideoAsync(
                "Bulk delete running",
                VideoStreamType.Permanent,
                ["https://cdn.example/one.ts"],
                VideoStreamStatus.Stopped);
            var second = await CreateStreamingVideoAsync(
                "Bulk type running",
                VideoStreamType.Permanent,
                ["https://cdn.example/two.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(first);
            await PlantLiveConnectionAsync(subscriptionId, second);

            using (var started = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "start", ids = new[] { first, second } }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_streams_bulk_completed");
            }

            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            var firstHandle = HandleFor(first);
            var secondHandle = HandleFor(second);

            using (var deleted = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "delete", ids = new[] { first } }))
            {
                Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
                using var body = await ReadJsonAsync(deleted);
                Assert.Equal(1, body.RootElement.GetProperty("succeeded").GetInt32());
            }

            Assert.True(firstHandle.Terminated);
            Assert.False(secondHandle.Terminated);
            Assert.Null(await ReadStreamAsync(first));

            using (var changed = await PostAdminJsonAsync(
                       "/admin/video-streams/bulk",
                       new { action = "change-type", ids = new[] { second }, type = "redirect" }))
            {
                Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
                using var body = await ReadJsonAsync(changed);
                Assert.Equal(1, body.RootElement.GetProperty("succeeded").GetInt32());
            }

            Assert.True(secondHandle.Terminated);
            var secondRow = (await ReadStreamAsync(second))!;
            Assert.Equal(VideoStreamType.Redirect, secondRow.Type);
            Assert.Null(secondRow.ProcessPid);

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row => Assert.NotNull(row.EndedAt));

            await Task.Delay(150, ct);
            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
        }

        [Fact]
        public async Task ImportOverwriteOfRunningGeneratedStreamTearsDownProcessAndClearsPid()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var name = "Import overwrite " + Guid.NewGuid().ToString("N")[..8];
            var streamId = await CreateStreamingVideoAsync(
                name,
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);
            var categoryId = (await ReadStreamAsync(streamId))!.CategoryId;

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            var playlist = $"#EXTM3U\n#EXTINF:-1,{name}\nhttps://cdn.example/imported.ts\n";

            using (var imported = await ImportOverwriteAsync(playlist, categoryId.ToString()))
            {
                await AssertCodeAsync(imported, HttpStatusCode.OK, "video_streams_import_completed");
                using var body = await ReadJsonAsync(imported);
                Assert.Equal(1, body.RootElement.GetProperty("updated").GetInt32());
            }

            Assert.True(handle.Terminated);
            var row = (await ReadStreamAsync(streamId))!;
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);

            var live = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.NotNull(live.EndedAt);

            await Task.Delay(150, ct);
            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
        }

        [Fact]
        public async Task DeleteRefusesWhenRunningProcessCannotBeConfirmedStoppedAndKeepsRowAndTracking()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Delete unconfirmed",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            handle.CompletesOnTerminate = false;

            try
            {
                using (var deleted = await DeleteAsync(
                           $"/admin/video-streams/{streamId}",
                           await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(deleted, HttpStatusCode.ServiceUnavailable, "video_stream_process_unavailable");
                }

                var row = (await ReadStreamAsync(streamId))!;
                Assert.Equal(handle.Pid, row.ProcessPid);
                Assert.Equal(VideoStreamStatus.Running, row.Status);
                Assert.False(handle.HasExited);
                Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
                var live = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
                Assert.Null(live.EndedAt);

                var supervisor = Fixture.Factory.Services.GetRequiredService<IStreamProcessSupervisor>();
                Assert.True(supervisor.HasRuntime(streamId));
                Assert.True(supervisor.HasLiveProcess(streamId));
            }
            finally
            {
                handle.CompletesOnTerminate = true;
                await Fixture.Factory.Services.GetRequiredService<StreamProcessSupervisor>()
                    .StopAsync(ct);
            }
        }

        [Fact]
        public async Task PatchTypeChangeRefusesWhenRunningProcessCannotBeConfirmedStopped()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Type change unconfirmed",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            handle.CompletesOnTerminate = false;

            try
            {
                using (var patched = await PatchJsonAsync(
                           $"/admin/video-streams/{streamId}",
                           new { type = "ondemand" },
                           await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(patched, HttpStatusCode.ServiceUnavailable, "video_stream_process_unavailable");
                }

                var row = (await ReadStreamAsync(streamId))!;
                Assert.Equal(VideoStreamType.Permanent, row.Type);
                Assert.Equal(handle.Pid, row.ProcessPid);
                Assert.False(handle.HasExited);
                Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
                Assert.Null(Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct)).EndedAt);
            }
            finally
            {
                handle.CompletesOnTerminate = true;
                await Fixture.Factory.Services.GetRequiredService<StreamProcessSupervisor>()
                    .StopAsync(ct);
            }
        }

        [Fact]
        public async Task ImportOverwriteRefusesWhenRunningProcessCannotBeConfirmedStopped()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var name = "Import unconfirmed " + Guid.NewGuid().ToString("N")[..8];
            var streamId = await CreateStreamingVideoAsync(
                name,
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var subscriptionId = await SeedLiveConnectionAsync(streamId);
            var row = (await ReadStreamAsync(streamId))!;
            var categoryId = row.CategoryId;

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;
            handle.CompletesOnTerminate = false;
            var playlist = $"#EXTM3U\n#EXTINF:-1,{name}\nhttps://cdn.example/imported.ts\n";

            try
            {
                using (var imported = await ImportOverwriteAsync(playlist, categoryId.ToString()))
                {
                    await AssertCodeAsync(imported, HttpStatusCode.ServiceUnavailable, "video_stream_process_unavailable");
                }

                var after = (await ReadStreamAsync(streamId))!;
                Assert.Equal(handle.Pid, after.ProcessPid);
                Assert.Equal(VideoStreamType.Permanent, after.Type);
                Assert.False(handle.HasExited);
                Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
                Assert.Null(Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct)).EndedAt);
            }
            finally
            {
                handle.CompletesOnTerminate = true;
                await Fixture.Factory.Services.GetRequiredService<StreamProcessSupervisor>()
                    .StopAsync(ct);
            }
        }

        [Fact]
        public async Task FailedPatchNameConflictDoesNotStopTheRunningGeneratedStream()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Name conflict running",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var row = (await ReadStreamAsync(streamId))!;
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var streams = scope.ServiceProvider.GetRequiredService<Fluxy.Core.Streams.Repositories.IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<Fluxy.Core.Persistence.Interfaces.IUnitOfWork>();
                await streams.AddAsync(
                    new Fluxy.Core.Streams.Commands.VideoStreamWrite
                    {
                        Name = "Taken name",
                        Type = VideoStreamType.OnDemand,
                        Status = VideoStreamStatus.Stopped,
                        CategoryId = row.CategoryId,
                        DelayMinutes = 0,
                        ArchiveDays = 0,
                        VodItems = [],
                        Sources = ["https://cdn.example/other.ts"],
                        Files = []
                    },
                    ct);
                await unitOfWork.SaveChangesAsync(ct);
            }

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var handle = Assert.Single(Fixture.Factory.StreamRunner.Handles);
            var startedCount = Fixture.Factory.StreamRunner.Started.Count;

            using (var patched = await PatchJsonAsync(
                       $"/admin/video-streams/{streamId}",
                       new { type = "ondemand", name = "Taken name" },
                       await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(patched, HttpStatusCode.Conflict, "video_stream_already_exists");
            }

            Assert.False(handle.Terminated);
            Assert.Equal(handle.Pid, (await ReadStreamAsync(streamId))!.ProcessPid);
            Assert.Equal(startedCount, Fixture.Factory.StreamRunner.Started.Count);
        }

        [Fact]
        public async Task RestartWithStalePersistedManagedPidKillsVerifiedProcessThenLaunches()
        {
            var ct = TestContext.Current.CancellationToken;
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var streamId = await CreateStreamingVideoAsync(
                "Stale pid restart",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await SetPidAsync(streamId, 7777);
            Fixture.Factory.StreamRunner.Inspections[7777] =
                ManagedProcessInspection.Verified(7777);

            using (var restarted = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/restart", new { }))
            {
                await AssertCodeAsync(restarted, HttpStatusCode.OK, "video_stream_restarted");
            }

            Assert.Contains(Fixture.Factory.StreamRunner.TerminatedVerified, item => item.Pid == 7777);
            var row = (await ReadStreamAsync(streamId))!;
            Assert.NotEqual(7777, row.ProcessPid);
            Assert.NotNull(row.ProcessPid);
            Assert.Single(Fixture.Factory.StreamRunner.Started);
        }

        private async Task<Guid> SeedLiveConnectionAsync(Guid streamId)
        {
            var bouquet = await CreateBouquetAsync("Live B " + Guid.NewGuid().ToString("N")[..6]);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);
            await PlantLiveConnectionAsync(subscriptionId, streamId);
            return subscriptionId;
        }

        private async Task PlantLiveConnectionAsync(Guid subscriptionId, Guid streamId)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                subscriptionId,
                Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream,
                streamId,
                Fixture.Clock.GetUtcNow().AddMinutes(-1),
                cancellationToken: TestContext.Current.CancellationToken);
        }

        private Fluxy.IntegrationTests.Infrastructure.Fakes.FakeStreamProcessHandle HandleFor(Guid streamId)
        {
            var marker = streamId.ToString("N");
            var index = Fixture.Factory.StreamRunner.Started
                .FindIndex(spec => spec.WorkingDirectory.Contains(marker, StringComparison.Ordinal));
            Assert.True(index >= 0);
            return Fixture.Factory.StreamRunner.Handles[index];
        }

        private async Task<HttpResponseMessage> ImportOverwriteAsync(string playlist, string categoryId)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("permanent"), "type");
            form.Add(new StringContent(categoryId), "categoryId");
            form.Add(new StringContent("true"), "overwriteExistingSettings");
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(playlist));
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/x-mpegurl");
            form.Add(file, "playlist", "playlist.m3u");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/video-streams/import")
            {
                Content = form
            };
            request.Headers.Add("X-CSRF-Token", await GetCsrfTokenAsync());
            return await Client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        private async Task SetPidAsync(Guid streamId, int? pid)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await streams.SetProcessPidAsync(streamId, pid, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
    }
}
