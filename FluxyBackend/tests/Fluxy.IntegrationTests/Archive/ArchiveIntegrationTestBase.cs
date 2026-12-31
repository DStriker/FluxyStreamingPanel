using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Streaming;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Archive
{
    /// <summary>
    /// Shared helpers for the archive and timeshift integration suites: seeding archive days,
    /// synthetic recording rows/manifests/media, ingest chunks, live connection rows and reading
    /// the durable index through the real repositories.
    /// </summary>
    public abstract class ArchiveIntegrationTestBase : StreamingIntegrationTestBase
    {
        protected ArchiveIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected ArchiveOutputStore ArchiveStore
        {
            get
            {
                using var scope = Fixture.Factory.Services.CreateScope();
                return scope.ServiceProvider.GetRequiredService<ArchiveOutputStore>();
            }
        }

        protected Lease WithComposerPoll(int milliseconds = 25)
        {
            var options = Fixture.Factory.Services.GetRequiredService<StreamingOptions>();
            var previous = options.ArchiveComposerPollMilliseconds;
            options.ArchiveComposerPollMilliseconds = milliseconds;
            return new Lease(() => options.ArchiveComposerPollMilliseconds = previous);
        }

        protected async Task SetArchiveAsync(
            Guid streamId,
            int archiveDays,
            Guid? epgSourceId = null,
            string? epgChannelKey = null,
            int? processPid = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await ExecuteSqlAsync(
                "update video_streams set archive_days = @archive_days, " +
                "epg_source_id = @epg_source_id, epg_channel_key = @epg_channel_key, " +
                "process_pid = coalesce(@process_pid, process_pid) where id = @id",
                ct,
                ("@archive_days", archiveDays),
                ("@epg_source_id", (object?)epgSourceId ?? DBNull.Value),
                ("@epg_channel_key", (object?)epgChannelKey ?? DBNull.Value),
                ("@process_pid", (object?)processPid ?? DBNull.Value),
                ("@id", streamId));
        }

        protected async Task UpdateArchiveDaysAsync(Guid streamId, int archiveDays)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<Fluxy.Core.Streams.Interfaces.IVideoStreamService>();
            var outcome = await service.UpdateAsync(
                streamId,
                new VideoStreamPatch { ArchiveDays = archiveDays },
                TestContext.Current.CancellationToken);
            Assert.Equal(Fluxy.Core.Streams.Enums.VideoStreamAction.Updated, outcome.Action);
        }

        protected async Task<IReadOnlyList<ArchiveRecording>> ReadArchiveRowsAsync(Guid streamId)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
            var rows = await repository.ListAllAsync(TestContext.Current.CancellationToken);
            return rows.Where(row => row.StreamId == streamId).ToList();
        }

        protected async Task<Guid> SeedRecordingAsync(
            Guid streamId,
            params (DateTimeOffset Start, DateTimeOffset End, string Bytes)[] chunks)
        {
            var ct = TestContext.Current.CancellationToken;
            var store = ArchiveStore;
            var recordingId = Guid.NewGuid();
            Directory.CreateDirectory(store.RecordingDirectory(streamId));
            var media = chunks.SelectMany(chunk => Encoding.ASCII.GetBytes(chunk.Bytes)).ToArray();
            File.WriteAllBytes(store.RecordingPath(streamId, recordingId), media);
            var manifestChunks = new List<ArchiveChunk>();
            long offset = 0;

            foreach (var chunk in chunks)
            {
                var bytes = Encoding.ASCII.GetBytes(chunk.Bytes);
                manifestChunks.Add(new ArchiveChunk
                {
                    Start = chunk.Start,
                    End = chunk.End,
                    ByteOffset = offset,
                    ByteLength = bytes.Length
                });
                offset += bytes.Length;
            }

            var manifest = new ArchiveManifest
            {
                Version = 1,
                RecordingId = recordingId,
                StreamId = streamId,
                Chunks = manifestChunks.ToArray()
            };
            Assert.True(await store.WriteManifestAsync(streamId, recordingId, manifest, ct));

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await repository.AddAsync(
                    new ArchiveRecording
                    {
                        Id = recordingId,
                        StreamId = streamId,
                        StartedAt = chunks[0].Start,
                        EndedAt = chunks[^1].End,
                        SizeBytes = media.Length,
                        Kind = ArchiveRecordingKind.Hourly
                    },
                    ct);
                await unitOfWork.SaveChangesAsync(ct);
            }

            return recordingId;
        }

        protected async Task<Guid> SeedActiveRecordingWithExtraTailAsync(
            Guid streamId,
            string committedBytes,
            byte[] extraTail)
        {
            var ct = TestContext.Current.CancellationToken;
            var store = ArchiveStore;
            var recordingId = Guid.NewGuid();
            var start = Fixture.Clock.GetUtcNow().AddMinutes(-10);
            var end = start.AddSeconds(2);
            Directory.CreateDirectory(store.RecordingDirectory(streamId));
            var bytes = Encoding.ASCII.GetBytes(committedBytes);
            using (var stream = new FileStream(store.RecordingPath(streamId, recordingId), FileMode.Create, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Write(extraTail);
            }

            var manifest = new ArchiveManifest
            {
                Version = 1,
                RecordingId = recordingId,
                StreamId = streamId,
                Chunks =
                [
                    new ArchiveChunk
                    {
                        Start = start,
                        End = end,
                        ByteOffset = 0,
                        ByteLength = bytes.Length
                    }
                ]
            };
            Assert.True(await store.WriteManifestAsync(streamId, recordingId, manifest, ct));

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await repository.AddAsync(
                new ArchiveRecording
                {
                    Id = recordingId,
                    StreamId = streamId,
                    StartedAt = start,
                    EndedAt = null,
                    SizeBytes = 0,
                    Kind = ArchiveRecordingKind.Hourly
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);
            return recordingId;
        }

        protected async Task<Guid> SeedLiveConnectionAsync(
            Guid subscriptionId,
            ConnectionStreamKind kind,
            Guid streamId)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            return await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                subscriptionId,
                kind,
                streamId,
                Fixture.Clock.GetUtcNow().AddMinutes(-1),
                endedAt: null,
                cancellationToken: ct);
        }

        protected async Task<bool> IsConnectionLiveAsync(Guid connectionId)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new Npgsql.NpgsqlCommand(
                "select ended_at is null from connection_logs where id = @id",
                connection);
            command.Parameters.AddWithValue("id", connectionId);
            var value = await command.ExecuteScalarAsync(ct);
            return value is bool live && live;
        }

        protected async Task<IReadOnlyList<long>> ReadFailureReasonsAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new Npgsql.NpgsqlCommand(
                "select reason from api_request_failures order by created_at, id",
                connection);
            var rows = new List<long>();
            await using var reader = await command.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                rows.Add(Convert.ToInt64(reader.GetInt16(0)));
            }

            return rows;
        }

        protected int LastArchiveRecorderHandlePid(Guid streamId)
        {
            var ingest = ArchiveStore.IngestDirectory(streamId);
            var runner = Fixture.Factory.StreamRunner;
            var index = runner.Started.FindLastIndex(spec =>
                string.Equals(spec.OutputMarker, ingest, StringComparison.Ordinal));
            Assert.True(index >= 0, "No archive recorder was started for the stream.");
            return runner.Handles[index].Pid;
        }

        protected sealed class Lease : IDisposable
        {
            private readonly Action _restore;

            public Lease(Action restore) => _restore = restore;

            public void Dispose() => _restore();
        }
    }
}
