using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Streaming.Options;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class StreamOutputStoreTests : IDisposable
    {
        private readonly string _root;
        private readonly StreamOutputStore _store;

        public StreamOutputStoreTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-output-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _store = new StreamOutputStore(new StreamingOptions { OutputRoot = _root });
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public void PathsAreDerivedFromCanonicalGuidOnly()
        {
            var id = Guid.Parse("12345678-1234-1234-1234-1234567890ab");
            Assert.Equal(
                Path.Combine(_root, "streams", "123456781234123412341234567890ab"),
                _store.StreamDirectory(id));
            Assert.Equal(
                Path.Combine(_root, "streams", "123456781234123412341234567890ab", "hls", "index.m3u8"),
                _store.PlaylistPath(id));
            var runId = Guid.NewGuid();
            Assert.Equal(
                Path.Combine(_root, "transcodes", "vod", "123456781234123412341234567890ab", $"{runId:N}.mp4"),
                _store.TranscodeOutputPath(false, id, runId, "mp4"));
        }

        [Fact]
        public void SegmentResolutionRejectsTraversalAndUnsafeNames()
        {
            var id = Guid.NewGuid();
            var hls = _store.PrepareAttemptDirectory(id);
            File.WriteAllBytes(Path.Combine(hls, "seg_000001.ts"), [1]);

            Assert.True(_store.TryResolveSegment(id, "seg_000001.ts", out var path));
            Assert.Equal(Path.Combine(hls, "seg_000001.ts"), path);
            File.WriteAllBytes(Path.Combine(hls, "seg_1000000.ts"), [1]);
            Assert.True(_store.TryResolveSegment(id, "seg_1000000.ts", out _));
            Assert.False(_store.TryResolveSegment(id, "seg_1234567890123.ts", out _));
            Assert.False(_store.TryResolveSegment(id, "../index.m3u8", out _));
            Assert.False(_store.TryResolveSegment(id, "..\\streams\\x.ts", out _));
            Assert.False(_store.TryResolveSegment(id, "seg_1.ts", out _));
            Assert.False(_store.TryResolveSegment(id, "seg_00001.ts", out _));
            Assert.False(_store.TryResolveSegment(id, "index.m3u8", out _));
            Assert.False(_store.TryResolveSegment(id, "/etc/passwd", out _));
        }

        [Fact]
        public void PlaylistRewritePreservesCommentsAndAccessQueryAndDropsUnsafeLines()
        {
            var playlist =
                "#EXTM3U\n"
                + "#EXT-X-TARGETDURATION:4\n"
                + "#EXTINF:4.0,\n"
                + "seg_000001.ts\n"
                + "../escape.ts\n"
                + "https://evil.example/seg.ts\n"
                + "#EXTINF:4.0,\n"
                + "seg_000002.ts\n";

            var session = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var rewritten = _store.RewritePlaylist(playlist, session, "play_token=a%2Bb&token=t");

            Assert.Contains("#EXTM3U\n", rewritten);
            Assert.Contains("#EXT-X-TARGETDURATION:4\n", rewritten);
            Assert.Contains($"seg_000001.ts?session={session:D}&play_token=a%2Bb&token=t\n", rewritten);
            Assert.Contains($"seg_000002.ts?session={session:D}&play_token=a%2Bb&token=t\n", rewritten);
            Assert.DoesNotContain("escape.ts", rewritten);
            Assert.DoesNotContain("evil.example", rewritten);

            var withoutAccess = _store.RewritePlaylist(playlist, session, null);
            Assert.Contains($"seg_000001.ts?session={session:D}\n", withoutAccess);
        }

        [Fact]
        public async Task ReadinessRequiresPlaylistAndNonEmptySegmentAndTimeoutZeroIsImmediate()
        {
            var id = Guid.NewGuid();
            Assert.False(await _store.WaitForReadyAsync(id, TimeSpan.Zero, TestContext.Current.CancellationToken));

            var hls = _store.PrepareAttemptDirectory(id);
            File.WriteAllText(Path.Combine(hls, "index.m3u8"), "#EXTM3U\n#EXTINF:4.0,\nseg_000001.ts\n");
            Assert.False(await _store.IsReadyAsync(id, TestContext.Current.CancellationToken));

            await File.WriteAllBytesAsync(
                Path.Combine(hls, "seg_000001.ts"),
                [1, 2],
                TestContext.Current.CancellationToken);
            Assert.True(await _store.IsReadyAsync(id, TestContext.Current.CancellationToken));
        }

        [Fact]
        public void ManagedOutputCheckOnlyAcceptsFilesUnderTheSameItemsDirectory()
        {
            var item = Guid.NewGuid();
            var other = Guid.NewGuid();
            var managed = Path.Combine(_root, "transcodes", "vod", item.ToString("N"), "run.mp4");
            var foreign = Path.Combine(_root, "transcodes", "vod", other.ToString("N"), "run.mp4");

            Assert.True(_store.IsManagedTranscodeOutput(managed, false, item));
            Assert.False(_store.IsManagedTranscodeOutput(foreign, false, item));
            Assert.False(_store.IsManagedTranscodeOutput("/originals/movie.mp4", false, item));
            Assert.False(_store.IsManagedTranscodeOutput(_store.TranscodeOutputDirectory(false, item), false, item));
            Assert.False(_store.IsManagedTranscodeOutput(managed, true, item));
        }

        [Fact]
        public void CleanTranscodeTempsRemovesStaleRunDirectories()
        {
            var stale = _store.TranscodeRunDirectory(Guid.NewGuid());
            Directory.CreateDirectory(stale);
            File.WriteAllText(Path.Combine(stale, "source.bin"), "x");

            _store.CleanTranscodeTemps();

            Assert.False(Directory.Exists(stale));
        }
    }
}
