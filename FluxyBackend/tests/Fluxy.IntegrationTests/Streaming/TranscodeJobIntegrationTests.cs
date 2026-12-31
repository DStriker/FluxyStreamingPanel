using System.Net;
using System.Text.Json;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Streaming
{
    public sealed class TranscodeJobIntegrationTests : StreamingIntegrationTestBase
    {
        public TranscodeJobIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        private sealed record JobView(string? State, string? Format, string? ErrorCode, string? Message);

        [Fact]
        public async Task SwitchFailureDeletesFinalManagedOutputAndKeepsOriginalSource()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceFile = NewTempFile();
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner();
            var itemId = await CreateStreamingVodAsync(
                "Switch fault VOD",
                VodType.Relay,
                sourceFile);
            var availabilityPath = $"/admin/video-on-demand/{itemId}/transcodes";
            var trigger = "fluxy_test_fail_vod_switch";

            try
            {
                await ExecuteSqlAsync(
                    $"create or replace function {trigger}() returns trigger as $$ begin " +
                    $"if new.id = '{itemId:D}'::uuid then raise exception 'injected switch failure'; end if; " +
                    "return new; end; $$ language plpgsql",
                    ct);
                await ExecuteSqlAsync($"drop trigger if exists {trigger} on vod_items", ct);
                await ExecuteSqlAsync(
                    $"create trigger {trigger} before update on vod_items for each row execute function {trigger}()",
                    ct);

                await PostTranscodeAsync(
                    $"/admin/video-on-demand/{itemId}/transcodes",
                    "mp4",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                var job = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("failed", job.State);
                Assert.Equal("transcode_failed", job.ErrorCode);

                Assert.Equal(sourceFile, (await ReadVodAsync(itemId))!.Source);
                Assert.True(File.Exists(sourceFile));
                var managedDir = Path.Combine(
                    Fixture.Factory.StreamingOutputDirectory,
                    "transcodes",
                    "vod",
                    itemId.ToString("N"));
                Assert.True(
                    !Directory.Exists(managedDir)
                    || !Directory.EnumerateFiles(managedDir).Any());
                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                await ExecuteSqlAsync($"drop trigger if exists {trigger} on vod_items", ct);
                await ExecuteSqlAsync($"drop function if exists {trigger}()", ct);
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task VodTranscodeSuccessSwitchesToManagedOutputPreservesOriginalAndCleansPreviousManagedOutput()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceFile = NewTempFile();
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner();
            var profileId = await CreateProfileAsync("VOD profile");
            var itemId = await CreateStreamingVodAsync(
                "Transcode VOD",
                VodType.Relay,
                sourceFile,
                transcodingProfileId: profileId);

            var availabilityPath = $"/admin/video-on-demand/{itemId}/transcodes";

            using (var before = await Client.GetAsync(availabilityPath, ct))
            {
                Assert.Equal(HttpStatusCode.OK, before.StatusCode);
                using var body = await ReadJsonAsync(before);
                Assert.True(body.RootElement.GetProperty("available").GetBoolean());
                Assert.Equal(5, body.RootElement.GetProperty("formats").GetArrayLength());
                Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("job").ValueKind);
            }

            try
            {
                await PostTranscodeAsync($"/admin/video-on-demand/{itemId}/transcodes", "mp4", HttpStatusCode.Accepted, "transcode_started");
                var firstJob = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("succeeded", firstJob.State);
                Assert.Equal("Mp4", firstJob.Format);
                Assert.Null(firstJob.ErrorCode);
                Assert.Null(firstJob.Message);

                var firstManaged = await ReadVodAsync(itemId);
                Assert.NotNull(firstManaged);
                Assert.Equal(VodType.Relay, firstManaged!.Type);
                Assert.StartsWith(
                    Path.Combine(Fixture.Factory.StreamingOutputDirectory, "transcodes", "vod", itemId.ToString("N")),
                    firstManaged.Source);
                Assert.EndsWith(".mp4", firstManaged.Source);
                Assert.True(File.Exists(firstManaged.Source));
                Assert.True(File.Exists(sourceFile));
                Assert.Single(TranscodeProcessSpecs());

                await PostTranscodeAsync($"/admin/video-on-demand/{itemId}/transcodes", "mkv", HttpStatusCode.Accepted, "transcode_started");
                var secondJob = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("succeeded", secondJob.State);
                Assert.Equal("Mkv", secondJob.Format);

                var secondManaged = await ReadVodAsync(itemId);
                Assert.NotNull(secondManaged);
                Assert.EndsWith(".mkv", secondManaged!.Source);
                Assert.NotEqual(firstManaged.Source, secondManaged.Source);
                Assert.False(File.Exists(firstManaged.Source));
                Assert.True(File.Exists(secondManaged.Source));
                Assert.True(File.Exists(sourceFile));
                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task DuplicateVodJobReturns409WhileRunningAndJobStatusIsObservable()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceFile = NewTempFile();
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner(hold: true);
            var profileId = await CreateProfileAsync("Duplicate profile");
            var itemId = await CreateStreamingVodAsync(
                "Duplicate VOD",
                VodType.Relay,
                sourceFile,
                transcodingProfileId: profileId);
            var availabilityPath = $"/admin/video-on-demand/{itemId}/transcodes";

            try
            {
                await PostTranscodeAsync($"/admin/video-on-demand/{itemId}/transcodes", "mp4", HttpStatusCode.Accepted, "transcode_started");
                await PostTranscodeAsync($"/admin/video-on-demand/{itemId}/transcodes", "avi", HttpStatusCode.Conflict, "transcode_in_progress");
                await WaitForTranscodeProcessCountAsync(1);

                var running = await ReadJobAsync(availabilityPath, ct);
                Assert.Equal("running", running.State);
                Assert.Equal("Mp4", running.Format);
                Assert.Single(TranscodeProcessSpecs());
                Fixture.Factory.StreamRunner.Handles[^1].SignalExit(0);

                var done = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("succeeded", done.State);
                Assert.True(File.Exists((await ReadVodAsync(itemId))!.Source));
            }
            finally
            {
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task VodSourceChangedDuringEncodingFailsSourceChangedWithoutClobbering()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceFile = NewTempFile();
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner(hold: true);
            var profileId = await CreateProfileAsync("Changed profile");
            var itemId = await CreateStreamingVodAsync(
                "Changed VOD",
                VodType.Relay,
                sourceFile,
                transcodingProfileId: profileId);
            var availabilityPath = $"/admin/video-on-demand/{itemId}/transcodes";

            try
            {
                await PostTranscodeAsync($"/admin/video-on-demand/{itemId}/transcodes", "mp4", HttpStatusCode.Accepted, "transcode_started");
                await WaitForTranscodeProcessCountAsync(1);
                const string replacement = "https://cdn.example/replaced.mp4";
                await ExecuteSqlAsync(
                    "update vod_items set source = @source where id = @id",
                    ct,
                    ("@source", replacement),
                    ("@id", itemId));

                Fixture.Factory.StreamRunner.Handles[^1].SignalExit(0);

                var failed = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("failed", failed.State);
                Assert.Equal("source_changed", failed.ErrorCode);
                Assert.False(string.IsNullOrWhiteSpace(failed.Message));
                Assert.DoesNotContain("cdn.example", failed.Message);

                var row = await ReadVodAsync(itemId);
                Assert.Equal(replacement, row!.Source);
                Assert.Equal(
                    0,
                    Directory.Exists(Path.Combine(Fixture.Factory.StreamingOutputDirectory, "transcodes", "vod", itemId.ToString("N")))
                        ? Directory.EnumerateFiles(Path.Combine(Fixture.Factory.StreamingOutputDirectory, "transcodes", "vod", itemId.ToString("N"))).Count()
                        : 0);
                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task VodAcquisitionFailureAndFfmpegFailureExposeSafeCodesAndKeepRow()
        {
            var ct = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner();

            var missingId = await CreateStreamingVodAsync(
                "Missing source VOD",
                VodType.Relay,
                "definitely-missing-source.mp4");
            var missingPath = $"/admin/video-on-demand/{missingId}/transcodes";

            await PostTranscodeAsync($"/admin/video-on-demand/{missingId}/transcodes", "mp4", HttpStatusCode.Accepted, "transcode_started");
            var missingJob = await WaitForTerminalJobAsync(missingPath, ct);
            Assert.Equal("failed", missingJob.State);
            Assert.Equal("source_unavailable", missingJob.ErrorCode);
            Assert.Equal("definitely-missing-source.mp4", (await ReadVodAsync(missingId))!.Source);
            Assert.Empty(TranscodeProcessSpecs());

            var sourceFile = NewTempFile();

            try
            {
                ConfigureTranscodeRunner(exitCode: 1);
                var failingId = await CreateStreamingVodAsync("Failing VOD", VodType.Relay, sourceFile);
                var failingPath = $"/admin/video-on-demand/{failingId}/transcodes";

                await PostTranscodeAsync($"/admin/video-on-demand/{failingId}/transcodes", "flv", HttpStatusCode.Accepted, "transcode_started");
                var failingJob = await WaitForTerminalJobAsync(failingPath, ct);
                Assert.Equal("failed", failingJob.State);
                Assert.Equal("transcode_failed", failingJob.ErrorCode);
                Assert.Equal(sourceFile, (await ReadVodAsync(failingId))!.Source);
                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task EpisodeTranscodeSuccessUsesSeriesProfileAndSwitchesEpisodeSource()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceFile = NewTempFile();
            await CreateAdminAndSignInAsync();
            ConfigureTranscodeRunner();
            var profileId = await CreateProfileAsync("Series profile");
            var seriesId = await CreateStreamingSeriesAsync("Transcode series");
            await ExecuteSqlAsync(
                "update series set transcoding_profile_id = @profile where id = @id",
                ct,
                ("@profile", profileId),
                ("@id", seriesId));
            var episodeId = await CreateStreamingEpisodeAsync(
                seriesId,
                1,
                1,
                "Pilot",
                EpisodeType.Relay,
                sourceFile);
            var availabilityPath = $"/admin/series/{seriesId}/episodes/{episodeId}/transcodes";

            try
            {
                using (var before = await Client.GetAsync(availabilityPath, ct))
                {
                    Assert.Equal(HttpStatusCode.OK, before.StatusCode);
                    using var body = await ReadJsonAsync(before);
                    Assert.True(body.RootElement.GetProperty("available").GetBoolean());
                    Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("job").ValueKind);
                }

                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeId}/transcodes",
                    "mkv",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                var job = await WaitForTerminalJobAsync(availabilityPath, ct);
                Assert.Equal("succeeded", job.State);
                Assert.Equal("Mkv", job.Format);

                await using var scope = Fixture.Factory.Services.CreateAsyncScope();
                var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                var episode = await episodes.GetAsync(seriesId, episodeId, ct);
                Assert.NotNull(episode);
                Assert.Equal(EpisodeType.Relay, episode!.Type);
                Assert.StartsWith(
                    Path.Combine(Fixture.Factory.StreamingOutputDirectory, "transcodes", "episodes", episodeId.ToString("N")),
                    episode.Source);
                Assert.EndsWith(".mkv", episode.Source);
                Assert.True(File.Exists(episode.Source));
                Assert.True(File.Exists(sourceFile));
                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                File.Delete(sourceFile);
            }
        }

        [Fact]
        public async Task EpisodeSourceOrParentProfileChangeFailsSourceChangedAndConcurrencyIsPerEpisode()
        {
            var ct = TestContext.Current.CancellationToken;
            var sourceA = NewTempFile();
            var sourceB = NewTempFile();
            var sourceC = NewTempFile();
            await CreateAdminAndSignInAsync();
            var profileId = await CreateProfileAsync("Episode concurrency profile");
            var otherProfileId = await CreateProfileAsync("Episode other profile");
            var seriesId = await CreateStreamingSeriesAsync("Concurrent series");
            await ExecuteSqlAsync(
                "update series set transcoding_profile_id = @profile where id = @id",
                ct,
                ("@profile", profileId),
                ("@id", seriesId));
            var episodeA = await CreateStreamingEpisodeAsync(seriesId, 1, 1, "A", EpisodeType.Relay, sourceA);
            var episodeB = await CreateStreamingEpisodeAsync(seriesId, 1, 2, "B", EpisodeType.Relay, sourceB);
            var episodeC = await CreateStreamingEpisodeAsync(seriesId, 1, 3, "C", EpisodeType.Relay, sourceC);

            try
            {
                ConfigureTranscodeRunner(hold: true);
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeA}/transcodes",
                    "mp4",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeA}/transcodes",
                    "mp4",
                    HttpStatusCode.Conflict,
                    "transcode_in_progress");
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeA}/transcodes",
                    "mp4",
                    HttpStatusCode.Conflict,
                    "transcode_in_progress");
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeC}/transcodes",
                    "avi",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                await WaitForTranscodeProcessCountAsync(2);

                Assert.Equal(2, TranscodeProcessSpecs().Count);
                var jobA = await ReadJobAsync($"/admin/series/{seriesId}/episodes/{episodeA}/transcodes", ct);
                var jobC = await ReadJobAsync($"/admin/series/{seriesId}/episodes/{episodeC}/transcodes", ct);
                Assert.Equal("running", jobA.State);
                Assert.Equal("Mp4", jobA.Format);
                Assert.Equal("running", jobC.State);
                Assert.Equal("Avi", jobC.Format);

                Fixture.Factory.StreamRunner.Handles[^2].SignalExit(0);
                Fixture.Factory.StreamRunner.Handles[^1].SignalExit(0);
                Assert.Equal(
                    "succeeded",
                    (await WaitForTerminalJobAsync($"/admin/series/{seriesId}/episodes/{episodeA}/transcodes", ct)).State);
                Assert.Equal(
                    "succeeded",
                    (await WaitForTerminalJobAsync($"/admin/series/{seriesId}/episodes/{episodeC}/transcodes", ct)).State);

                // Source changed during encoding -> source_changed, row untouched.
                ConfigureTranscodeRunner(hold: true);
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeB}/transcodes",
                    "mp4",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                await WaitForTranscodeProcessCountAsync(3);
                const string replacement = "https://cdn.example/episode-replaced.mp4";
                await ExecuteSqlAsync(
                    "update series_episodes set source = @source where id = @id",
                    ct,
                    ("@source", (object)replacement),
                    ("@id", (object)episodeB));
                Fixture.Factory.StreamRunner.Handles[^1].SignalExit(0);
                var changedSource = await WaitForTerminalJobAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeB}/transcodes",
                    ct);
                Assert.Equal("source_changed", changedSource.ErrorCode);

                await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
                {
                    var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                    var episode = await episodes.GetAsync(seriesId, episodeB, ct);
                    Assert.Equal(replacement, episode!.Source);
                    Assert.Equal(EpisodeType.Relay, episode.Type);
                }

                // Parent series profile changed during encoding -> source_changed.
                var episodeD = await CreateStreamingEpisodeAsync(seriesId, 2, 1, "D", EpisodeType.Relay, sourceB);
                ConfigureTranscodeRunner(hold: true);
                await PostTranscodeAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeD}/transcodes",
                    "mp4",
                    HttpStatusCode.Accepted,
                    "transcode_started");
                await WaitForTranscodeProcessCountAsync(4);
                await ExecuteSqlAsync(
                    "update series set transcoding_profile_id = @profile where id = @id",
                    ct,
                    ("@profile", otherProfileId),
                    ("@id", seriesId));
                Fixture.Factory.StreamRunner.Handles[^1].SignalExit(0);
                var changedProfile = await WaitForTerminalJobAsync(
                    $"/admin/series/{seriesId}/episodes/{episodeD}/transcodes",
                    ct);
                Assert.Equal("source_changed", changedProfile.ErrorCode);

                await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
                {
                    var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                    var episode = await episodes.GetAsync(seriesId, episodeD, ct);
                    Assert.Equal(sourceB, episode!.Source);
                    Assert.Equal(EpisodeType.Relay, episode.Type);
                }

                Assert.Empty(TranscodeTempFiles());
            }
            finally
            {
                File.Delete(sourceA);
                File.Delete(sourceB);
                File.Delete(sourceC);
            }
        }

        private static string NewTempFile()
        {
            var path = Path.Combine(Path.GetTempPath(), "fluxy-transcode-src-" + Guid.NewGuid().ToString("N") + ".mp4");
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            return path;
        }

        private async Task<Guid> CreateProfileAsync(string name)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            return await TestDataSeeder.CreateTranscodingProfileAsync(
                scope.ServiceProvider,
                name + " " + Guid.NewGuid().ToString("N")[..6],
                TestContext.Current.CancellationToken);
        }

        private void ConfigureTranscodeRunner(bool hold = false, int exitCode = 0, bool writeOutput = true)
        {
            EnableFakeFfmpeg();
            Fixture.Factory.StreamRunner.OnStarted = (spec, handle) =>
            {
                if (!spec.WorkingDirectory.Contains(".tmp", StringComparison.Ordinal))
                {
                    return;
                }

                if (writeOutput)
                {
                    var outputPath = spec.Arguments[^1];
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllBytes(outputPath, [1, 2, 3]);
                }

                if (!hold)
                {
                    handle.SignalExit(exitCode);
                }
            };
        }

        private async Task PostTranscodeAsync(
            string path,
            string format,
            HttpStatusCode status,
            string code)
        {
            using var response = await PostAdminJsonAsync(path, new { format });
            await AssertCodeAsync(response, status, code);
        }

        private async Task<JobView> ReadJobAsync(string availabilityPath, CancellationToken ct)
        {
            using var response = await Client.GetAsync(availabilityPath, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            if (!root.TryGetProperty("job", out var job) || job.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return new JobView(null, null, null, null);
            }

            return new JobView(
                job.GetProperty("state").GetString(),
                job.GetProperty("format").GetString(),
                job.TryGetProperty("errorCode", out var error) && error.ValueKind is not JsonValueKind.Null
                    ? error.GetString()
                    : null,
                job.TryGetProperty("message", out var message) && message.ValueKind is not JsonValueKind.Null
                    ? message.GetString()
                    : null);
        }

        private async Task<JobView> WaitForTerminalJobAsync(string availabilityPath, CancellationToken ct)
        {
            JobView view = new(null, null, null, null);
            await WaitUntilAsync(async () =>
            {
                view = await ReadJobAsync(availabilityPath, ct);
                return view.State is "succeeded" or "failed";
            });
            return view;
        }

        private async Task<Core.Vod.Models.VodItem?> ReadVodAsync(Guid id)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var vods = scope.ServiceProvider.GetRequiredService<IVodRepository>();
            return await vods.GetAsync(id, TestContext.Current.CancellationToken);
        }

        private async Task WaitForTranscodeProcessCountAsync(int count)
        {
            await WaitUntilAsync(() => Task.FromResult(TranscodeProcessSpecs().Count == count));
        }

        private IReadOnlyList<Core.Streaming.Models.StreamProcessSpec> TranscodeProcessSpecs()
            => Fixture.Factory.StreamRunner.Started
                .Where(spec => spec.WorkingDirectory.Contains(".tmp", StringComparison.Ordinal))
                .ToList();

        private IReadOnlyList<string> TranscodeTempFiles()
        {
            var root = Path.Combine(Fixture.Factory.StreamingOutputDirectory, ".tmp", "transcodes");
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList()
                : [];
        }
    }
}
