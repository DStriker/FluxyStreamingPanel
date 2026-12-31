using Fluxy.Application.Streaming.Utils;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class StreamSourceRulesTests
    {
        [Theory]
        [InlineData("https://cdn.example/live.ts", true)]
        [InlineData("rtsp://camera.example/stream", true)]
        [InlineData("rtsps://camera.example/stream", true)]
        [InlineData("rtmp://ingest.example/app/key", true)]
        [InlineData("rtmps://ingest.example/app", true)]
        [InlineData("srt://receiver.example:9000", true)]
        [InlineData("udp://239.0.0.1:1234", true)]
        [InlineData("rtp://239.0.0.1:5678", true)]
        [InlineData("udp://example.com:1234", false)]
        [InlineData("udp://239.0.0.1", false)]
        [InlineData("rtp://239.0.0.1", false)]
        [InlineData("ftp://example.com/x", false)]
        [InlineData("file:///etc/passwd", false)]
        [InlineData("/relative/path", false)]
        [InlineData("https://cdn.example/a\r\n-bad", false)]
        [InlineData("", false)]
        public void StreamSourceAllowlistAndHostRules(string source, bool valid)
        {
            Assert.Equal(valid, StreamSourceRules.TryNormalizeStreamUrl(source, out _));
        }

        [Fact]
        public void PlaylistEntriesMayBeHttpOrReadableLocalFilesOnly()
        {
            var root = Path.Combine(Path.GetTempPath(), "fluxy-source-rules-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                var file = Path.Combine(root, "video.mp4");
                File.WriteAllBytes(file, [1, 2, 3]);

                Assert.True(StreamSourceRules.TryNormalizePlaylistEntry("https://cdn.example/a.mp4", root, out var url));
                Assert.Equal("https://cdn.example/a.mp4", url);
                Assert.True(StreamSourceRules.TryNormalizePlaylistEntry("video.mp4", root, out var relative));
                Assert.Equal(Path.GetFullPath(file), relative);
                Assert.False(StreamSourceRules.TryNormalizePlaylistEntry("missing.mp4", root, out _));
                Assert.False(StreamSourceRules.TryNormalizePlaylistEntry("ftp://cdn.example/a.mp4", root, out _));
                Assert.False(StreamSourceRules.TryNormalizePlaylistEntry("https://cdn.example/a.mp4\r\n", root, out _));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void ConcatEntriesAreSingleQuoteEscapedSoNoDirectiveCanBeInjected()
        {
            Assert.Equal("it'\\''s.mp4", StreamSourceRules.EscapeConcatEntry("it's.mp4"));
            Assert.Equal(
                "file 'a'\\''b.mp4'",
                StreamSourceRules.FormatConcatLine(StreamSourceRules.EscapeConcatEntry("a'b.mp4")));
        }

        [Fact]
        public void RestreamHeadersKeepOnlyValidNameValueLines()
        {
            var normalized = StreamSourceRules.NormalizeRestreamHeaders(
                "Name: value\r\nAnother: two\nbroken\n:empty\nThird: three");
            Assert.Equal("Name: value\r\nAnother: two\r\nThird: three", normalized);
            Assert.Equal("Name: a\r\nInjected: b", StreamSourceRules.NormalizeRestreamHeaders("Name: a\r\nInjected: b"));
            Assert.Null(StreamSourceRules.NormalizeRestreamHeaders("broken"));
        }
    }
}
