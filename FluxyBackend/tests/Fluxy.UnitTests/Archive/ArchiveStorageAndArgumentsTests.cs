using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Streaming.Options;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Recorder argument list, archive path derivation, manifest validation/truncation and the
    /// configuration defaults.
    /// </summary>
    public sealed class ArchiveStorageAndArgumentsTests : IDisposable
    {
        private readonly string _root;
        private readonly StreamingOptions _options;
        private readonly ArchiveOutputStore _store;

        public ArchiveStorageAndArgumentsTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-archive-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _options = new StreamingOptions { OutputRoot = _root };
            _store = new ArchiveOutputStore(_options);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public void OptionsCarryDocumentedArchiveDefaults()
        {
            var defaults = new StreamingOptions();

            Assert.Equal(2, defaults.ArchiveChunkSeconds);
            Assert.Equal(250, defaults.ArchiveComposerPollMilliseconds);
            Assert.Equal(360, defaults.ArchiveMaxRecordingMinutes);
            Assert.Equal(300, defaults.ArchiveRetentionSweepSeconds);
            Assert.Equal(60, defaults.ArchiveOrphanGraceMinutes);
        }

        [Fact]
        public void RecorderArgumentsMatchTheDesignExactly()
        {
            var hls = Path.Combine(_root, "streams", "abc", "hls", "index.m3u8");
            var ingest = Path.Combine(_root, "archive", ".ingest", "abc");

            var args = FfmpegArgumentBuilder.BuildArchiveRecorder(hls, ingest, _options);

            Assert.Equal(
                new[]
                {
                    "-hide_banner", "-nostdin", "-loglevel", "warning",
                    "-live_start_index", "-1",
                    "-i", hls,
                    "-map", "0:v?", "-map", "0:a?",
                    "-c", "copy",
                    "-f", "segment",
                    "-segment_time", "2",
                    "-segment_format", "mpegts",
                    "-reset_timestamps", "1",
                    "-segment_start_number", "0",
                    "-segment_list_type", "csv",
                    "-segment_list_flags", "+live",
                    "-segment_list", Path.Combine(ingest, "segments.csv"),
                    "-y", Path.Combine(ingest, "chunk_%06d.ts")
                },
                args);
        }

        [Fact]
        public void RecorderArgumentsRefuseBlankAndControlPaths()
        {
            Assert.Throws<ArgumentException>(() =>
                FfmpegArgumentBuilder.BuildArchiveRecorder("bad\npath", "/tmp/ingest", _options));
            Assert.Throws<ArgumentException>(() =>
                FfmpegArgumentBuilder.BuildArchiveRecorder("/tmp/index.m3u8", " ", _options));
        }

        [Fact]
        public void PathsAreDerivedFromCanonicalGuidsUnderOutputRoot()
        {
            var streamId = Guid.Parse("12345678-1234-1234-1234-1234567890ab");
            var recordingId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

            Assert.Equal(Path.Combine(_root, "archive"), _store.ArchiveRoot);
            Assert.Equal(
                Path.Combine(_root, "archive", ".ingest", "123456781234123412341234567890ab"),
                _store.IngestDirectory(streamId));
            Assert.Equal(
                Path.Combine(
                    _root,
                    "archive",
                    "streams",
                    "123456781234123412341234567890ab",
                    "recordings",
                    "aaaaaaaabbbbccccddddeeeeeeeeeeee.ts"),
                _store.RecordingPath(streamId, recordingId));
            Assert.Equal(
                _store.RecordingPath(streamId, recordingId) + ".json",
                _store.ManifestPath(streamId, recordingId));
            Assert.True(_store.TryResolveRecordingPaths(streamId, recordingId, out var paths));
            Assert.Equal(_store.RecordingPath(streamId, recordingId), paths!.MediaPath);
            Assert.False(_store.TryResolveRecordingPaths(Guid.Empty, recordingId, out _));
        }

        [Fact]
        public void ChunkNameResolutionRejectsTraversalAndForeignNames()
        {
            var ingest = _store.IngestDirectory(Guid.NewGuid());

            Assert.True(_store.TryResolveChunkPath(ingest, "chunk_000000.ts", out var path));
            Assert.Equal(Path.Combine(ingest, "chunk_000000.ts"), path);
            Assert.False(_store.TryResolveChunkPath(ingest, "../chunk_000000.ts", out _));
            Assert.False(_store.TryResolveChunkPath(ingest, "seg_000001.ts", out _));
            Assert.False(_store.TryResolveChunkPath(ingest, "chunk_1.ts", out _));
            Assert.False(_store.TryResolveChunkPath(ingest, "/etc/chunk_000000.ts", out _));
        }

        [Fact]
        public async Task ManifestRoundTripsAtomicallyAndValidatesContiguousChunks()
        {
            var streamId = Guid.NewGuid();
            var recordingId = Guid.NewGuid();
            var start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
            Directory.CreateDirectory(_store.RecordingDirectory(streamId));
            File.WriteAllBytes(_store.RecordingPath(streamId, recordingId), new byte[12]);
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
                        End = start.AddSeconds(2),
                        ByteOffset = 0,
                        ByteLength = 5
                    },
                    new ArchiveChunk
                    {
                        Start = start.AddSeconds(2),
                        End = start.AddSeconds(4),
                        ByteOffset = 5,
                        ByteLength = 7
                    }
                ]
            };

            Assert.True(await _store.WriteManifestAsync(streamId, recordingId, manifest, TestContext.Current.CancellationToken));
            Assert.True(_store.TryLoadValidRecording(streamId, recordingId, out _, out var loaded, out var total));
            Assert.Equal(12, total);
            Assert.Equal(2, loaded!.Chunks.Length);
            Assert.Equal(5, loaded.Chunks[1].ByteOffset);
            Assert.Empty(Directory.GetFiles(_store.RecordingDirectory(streamId), "*.tmp-*"));

            // A non-contiguous byte map or a media file shorter than the manifest fails closed.
            var broken = manifest with
            {
                Chunks =
                [
                    manifest.Chunks[0],
                    manifest.Chunks[1] with { ByteOffset = 6 }
                ]
            };
            Assert.True(await _store.WriteManifestAsync(streamId, recordingId, broken, TestContext.Current.CancellationToken));
            Assert.False(_store.TryLoadValidRecording(streamId, recordingId, out _, out _, out _));

            Assert.True(await _store.WriteManifestAsync(streamId, recordingId, manifest, TestContext.Current.CancellationToken));
            File.WriteAllBytes(_store.RecordingPath(streamId, recordingId), new byte[11]);
            Assert.False(_store.TryLoadValidRecording(streamId, recordingId, out _, out _, out _));
        }

        [Fact]
        public void TruncateRemovesOnlyTheUncommittedTail()
        {
            var streamId = Guid.NewGuid();
            var recordingId = Guid.NewGuid();
            Directory.CreateDirectory(_store.RecordingDirectory(streamId));
            File.WriteAllBytes(_store.RecordingPath(streamId, recordingId), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);

            Assert.True(_store.TruncateRecording(streamId, recordingId, 6));
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, File.ReadAllBytes(_store.RecordingPath(streamId, recordingId)));
        }

        [Fact]
        public void RecordingFileNameParsingOnlyAcceptsGuidNames()
        {
            var id = Guid.NewGuid();

            Assert.True(ArchiveOutputStore.TryParseRecordingFileName($"{id:N}.ts", out var parsed, out var manifest));
            Assert.Equal(id, parsed);
            Assert.False(manifest);
            Assert.True(ArchiveOutputStore.TryParseRecordingFileName($"{id:N}.ts.json", out _, out manifest));
            Assert.True(manifest);
            Assert.False(ArchiveOutputStore.TryParseRecordingFileName("other.ts", out _, out _));
        }
    }
}
