using System.Net;
using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Archive
{
    /// <summary>
    /// Real-host archive startup recovery, retention sweep and configuration-change side effects
    /// over PostgreSQL and synthetic files.
    /// </summary>
    public sealed class ArchiveRecoveryRetentionIntegrationTests : ArchiveIntegrationTestBase
    {
        public ArchiveRecoveryRetentionIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task StartupRecoveryKillsVerifiedRecorderFinalizesActiveKeepsUnverifiedAndCleansFiles()
        {
            var ct = TestContext.Current.CancellationToken;
            var verifiedStream = await CreateStreamingVideoAsync(
                "Recover verified",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/a.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var unverifiedStream = await CreateStreamingVideoAsync(
                "Recover unverified",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/b.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var deadStream = await CreateStreamingVideoAsync(
                "Recover dead",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/c.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            await SetArchiveAsync(verifiedStream, 7);
            await ExecuteSqlAsync(
                "update video_streams set archive_recorder_pid = 1111 where id = @id",
                ct,
                ("@id", verifiedStream));
            await ExecuteSqlAsync(
                "update video_streams set archive_recorder_pid = 2222 where id = @id",
                ct,
                ("@id", unverifiedStream));
            await ExecuteSqlAsync(
                "update video_streams set archive_recorder_pid = 3333 where id = @id",
                ct,
                ("@id", deadStream));

            var runner = Fixture.Factory.StreamRunner;
            runner.Inspections[1111] = Fluxy.Core.Streaming.Models.ManagedProcessInspection.Verified(1111);
            runner.Inspections[2222] = Fluxy.Core.Streaming.Models.ManagedProcessInspection.NotVerified(2222);
            runner.Inspections[3333] = Fluxy.Core.Streaming.Models.ManagedProcessInspection.Missing(3333);

            var store = ArchiveStore;
            var validId = await SeedActiveRecordingWithExtraTailAsync(verifiedStream, "ABCD", [9, 9, 9]);
            var corruptId = await SeedActiveRecordingWithExtraTailAsync(verifiedStream, "XXXX", []);
            File.WriteAllText(store.ManifestPath(verifiedStream, corruptId), "not json");
            Directory.CreateDirectory(store.RecordingDirectory(verifiedStream));
            var orphanId = Guid.NewGuid();
            var orphanMedia = store.RecordingPath(verifiedStream, orphanId);
            File.WriteAllText(orphanMedia, "orphan");
            File.WriteAllText(orphanMedia + ".json", "{}");
            var staleIngest = store.IngestDirectory(Guid.NewGuid());
            Directory.CreateDirectory(staleIngest);
            File.WriteAllText(Path.Combine(staleIngest, "stale.txt"), "x");

            await Fixture.Factory.Services
                .GetRequiredService<ArchiveRecordingHostedService>()
                .StartAsync(ct);

            Assert.Contains(
                runner.TerminatedVerified,
                item => item.Pid == 1111 && item.Marker == store.IngestDirectory(verifiedStream));
            Assert.DoesNotContain(runner.TerminateCalls, item => item.Pid == 2222);
            Assert.DoesNotContain(runner.TerminateCalls, item => item.Pid == 3333);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                Assert.Null((await streams.GetAsync(verifiedStream, ct))!.ArchiveRecorderPid);
                Assert.Null((await streams.GetAsync(unverifiedStream, ct))!.ArchiveRecorderPid);
                Assert.Null((await streams.GetAsync(deadStream, ct))!.ArchiveRecorderPid);
            }

            var rows = await ReadArchiveRowsAsync(verifiedStream);
            var valid = Assert.Single(rows);
            Assert.Equal(validId, valid.Id);
            Assert.NotNull(valid.EndedAt);
            Assert.Equal(4, valid.SizeBytes);
            Assert.Equal("ABCD", Encoding.ASCII.GetString(File.ReadAllBytes(store.RecordingPath(verifiedStream, validId))));
            Assert.False(File.Exists(store.RecordingPath(verifiedStream, corruptId)));
            Assert.False(File.Exists(store.ManifestPath(verifiedStream, corruptId)));
            Assert.False(File.Exists(orphanMedia));
            Assert.False(File.Exists(orphanMedia + ".json"));
            Assert.False(Directory.Exists(staleIngest));
        }

        [Fact]
        public async Task StartupRecoveryKeepsPersistedPidWhenInspectionOrTerminationFailsOrIsUnconfirmed()
        {
            var ct = TestContext.Current.CancellationToken;
            var inspectThrowStream = await CreateStreamingVideoAsync(
                "Recover inspect throw",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/i.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var terminateThrowStream = await CreateStreamingVideoAsync(
                "Recover terminate throw",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/t.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var unconfirmedVerifiedStream = await CreateStreamingVideoAsync(
                "Recover unconfirmed verified",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/uv.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var unconfirmedNotVerifiedStream = await CreateStreamingVideoAsync(
                "Recover unconfirmed unverified",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/un.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            var confirmedStream = await CreateStreamingVideoAsync(
                "Recover confirmed",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/c.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);

            var pairs = new[]
            {
                (Stream: inspectThrowStream, Pid: 4111),
                (Stream: terminateThrowStream, Pid: 4222),
                (Stream: unconfirmedVerifiedStream, Pid: 4333),
                (Stream: unconfirmedNotVerifiedStream, Pid: 4444),
                (Stream: confirmedStream, Pid: 4555)
            };

            foreach (var (stream, pid) in pairs)
            {
                await ExecuteSqlAsync(
                    $"update video_streams set archive_recorder_pid = {pid} where id = @id",
                    ct,
                    ("@id", stream));
            }

            var runner = Fixture.Factory.StreamRunner;

            foreach (var (_, pid) in pairs)
            {
                runner.Inspections[pid] = Fluxy.Core.Streaming.Models.ManagedProcessInspection.Verified(pid);
            }

            runner.InspectFailure = (pid, _) => pid == 4111
                ? new InvalidOperationException("inspect failed")
                : null;
            runner.TerminateFailure = (pid, _) => pid == 4222
                ? new InvalidOperationException("terminate failed")
                : null;
            runner.PostTerminateInspections[4333] =
                Fluxy.Core.Streaming.Models.ManagedProcessInspection.Verified(4333);
            runner.PostTerminateInspections[4444] =
                Fluxy.Core.Streaming.Models.ManagedProcessInspection.NotVerified(4444);

            await Fixture.Factory.Services
                .GetRequiredService<ArchiveRecordingHostedService>()
                .StartAsync(ct);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();

                Assert.Equal(4111, (await streams.GetAsync(inspectThrowStream, ct))!.ArchiveRecorderPid);
                Assert.Equal(4222, (await streams.GetAsync(terminateThrowStream, ct))!.ArchiveRecorderPid);
                Assert.Equal(4333, (await streams.GetAsync(unconfirmedVerifiedStream, ct))!.ArchiveRecorderPid);
                Assert.Equal(4444, (await streams.GetAsync(unconfirmedNotVerifiedStream, ct))!.ArchiveRecorderPid);
                Assert.Null((await streams.GetAsync(confirmedStream, ct))!.ArchiveRecorderPid);
            }

            Assert.DoesNotContain(runner.TerminateCalls, item => item.Pid == 4111);
            Assert.Contains(runner.TerminateCalls, item => item.Pid == 4222);
            Assert.DoesNotContain(runner.TerminatedVerified, item => item.Pid == 4222);
            Assert.Contains(runner.TerminatedVerified, item => item.Pid == 4333);
            Assert.Contains(runner.TerminatedVerified, item => item.Pid == 4444);
            Assert.Contains(runner.TerminatedVerified, item => item.Pid == 4555);
        }

        [Fact]
        public async Task RetentionDeletesExpiredPurgesDisabledKeepsBoundaryRecentActiveAndCleansOldOrphans()
        {
            var ct = TestContext.Current.CancellationToken;
            var now = Fixture.Clock.GetUtcNow();
            var activeStream = await CreateStreamingVideoAsync(
                "Retention active",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/a.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Running);
            await SetArchiveAsync(activeStream, 2);
            var disabledStream = await CreateStreamingVideoAsync(
                "Retention disabled",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/b.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Running);
            await SetArchiveAsync(disabledStream, 0);

            var oldId = await SeedRecordingAsync(
                activeStream,
                (now.AddDays(-3), now.AddDays(-3).AddSeconds(2), "OLD"));
            var boundaryId = await SeedRecordingAsync(
                activeStream,
                (now.AddDays(-2).AddSeconds(-1), now.AddDays(-2).AddSeconds(1), "BND"));
            var recentId = await SeedRecordingAsync(
                activeStream,
                (now.AddDays(-1), now.AddDays(-1).AddSeconds(2), "NEW"));
            var activeId = await SeedActiveRecordingWithExtraTailAsync(activeStream, "ACT", []);
            var disabledId = await SeedRecordingAsync(
                disabledStream,
                (now.AddHours(-1), now.AddHours(-1).AddSeconds(2), "OFF"));

            var store = ArchiveStore;
            Directory.CreateDirectory(store.RecordingDirectory(activeStream));
            var oldOrphan = store.RecordingPath(activeStream, Guid.NewGuid());
            File.WriteAllText(oldOrphan, "old orphan");
            File.SetLastWriteTimeUtc(oldOrphan, now.UtcDateTime.AddHours(-2));
            var newOrphan = store.RecordingPath(activeStream, Guid.NewGuid());
            File.WriteAllText(newOrphan, "new orphan");
            File.SetLastWriteTimeUtc(newOrphan, now.UtcDateTime.AddMinutes(-1));

            var retention = Fixture.Factory.Services.GetRequiredService<ArchiveRetentionService>();
            await retention.RunSweepAsync(startup: false, ct);

            var rows = await ReadArchiveRowsAsync(activeStream);
            Assert.DoesNotContain(rows, row => row.Id == oldId);
            Assert.Contains(rows, row => row.Id == boundaryId);
            Assert.Contains(rows, row => row.Id == recentId);
            Assert.Contains(rows, row => row.Id == activeId);
            Assert.False(File.Exists(store.RecordingPath(activeStream, oldId)));
            Assert.False(File.Exists(store.ManifestPath(activeStream, oldId)));
            Assert.True(File.Exists(store.RecordingPath(activeStream, boundaryId)));
            Assert.True(File.Exists(store.RecordingPath(activeStream, recentId)));
            Assert.True(File.Exists(store.RecordingPath(activeStream, activeId)));
            Assert.Empty(await ReadArchiveRowsAsync(disabledStream));
            Assert.False(File.Exists(store.RecordingPath(disabledStream, disabledId)));
            Assert.False(File.Exists(oldOrphan));
            Assert.True(File.Exists(newOrphan));
        }

        [Fact]
        public async Task ArchiveDaysEnableStartsRecorderAndDisableCancelsTimeshiftAndRetentionPurges()
        {
            var ct = TestContext.Current.CancellationToken;
            using var poll = WithComposerPoll();
            EnableFakeFfmpeg();
            await CreateAdminAndSignInAsync();
            var bouquet = await CreateBouquetAsync("Config B");
            var streamId = await CreateStreamingVideoAsync(
                "Config Permanent",
                Fluxy.Core.Streams.Enums.VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                Fluxy.Core.Streams.Enums.VideoStreamStatus.Stopped);
            await SetArchiveAsync(streamId, 0);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var subscriptionId = await SeedStreamingSubscriptionAsync(NewPlaylistId(), [bouquet]);

            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            WriteFakeHlsPackage(streamId, Encoding.UTF8.GetBytes("SEG"));
            await WaitUntilAsync(async () => (await ReadStreamAsync(streamId))!.ActiveSource is not null);
            var seededId = await SeedRecordingAsync(
                streamId,
                (Fixture.Clock.GetUtcNow().AddMinutes(-5), Fixture.Clock.GetUtcNow().AddMinutes(-4), "SEED"));
            var liveTimeshift = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.Timeshift, streamId);

            await UpdateArchiveDaysAsync(streamId, 7);
            var store = ArchiveStore;
            var ingest = store.IngestDirectory(streamId);
            await WaitUntilAsync(async () =>
                (await ReadStreamAsync(streamId))!.ArchiveRecorderPid is not null
                && Fixture.Factory.StreamRunner.Started.Any(spec =>
                    string.Equals(spec.OutputMarker, ingest, StringComparison.Ordinal)));

            await UpdateArchiveDaysAsync(streamId, 0);

            await WaitUntilAsync(async () =>
                (await ReadStreamAsync(streamId))!.ArchiveRecorderPid is null
                && !await IsConnectionLiveAsync(liveTimeshift));
            Assert.Equal(Fluxy.Core.Streams.Enums.VideoStreamStatus.Running, (await ReadStreamAsync(streamId))!.Status);
            var handle = Fixture.Factory.StreamRunner.Handles[^1];
            Assert.True(handle.Terminated);

            var retention = Fixture.Factory.Services.GetRequiredService<ArchiveRetentionService>();
            await retention.RunSweepAsync(startup: false, ct);

            Assert.Empty(await ReadArchiveRowsAsync(streamId));
            Assert.False(File.Exists(store.RecordingPath(streamId, seededId)));

            using var stopped = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/stop", new { });
            await AssertCodeAsync(stopped, HttpStatusCode.OK, "video_stream_stopped");
        }
    }
}
