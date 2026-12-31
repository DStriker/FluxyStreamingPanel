using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Streaming.Options;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class LiveTsSegmentBodyTests : IDisposable
    {
        private readonly string _root;
        private readonly StreamOutputStore _store;
        private readonly Guid _streamId = Guid.NewGuid();

        public LiveTsSegmentBodyTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-live-ts-" + Guid.NewGuid().ToString("N"));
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

        private void WriteSegment(int number, string content)
            => File.WriteAllBytes(
                Path.Combine(_store.HlsDirectory(_streamId), StreamOutputStore.SegmentName(number)),
                Encoding.UTF8.GetBytes(content));

        private void WritePlaylist(params int[] numbers)
        {
            var builder = new StringBuilder("#EXTM3U\n");

            foreach (var number in numbers)
            {
                builder.Append("#EXTINF:4.0,\n");
                builder.Append(StreamOutputStore.SegmentName(number)).Append('\n');
            }

            File.WriteAllText(_store.PlaylistPath(_streamId), builder.ToString());
        }

        private static async Task<string> ReadAllAsync(Stream stream, int bytes, CancellationToken token)
        {
            var buffer = new byte[bytes];
            var total = 0;

            while (total < bytes)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total, bytes - total), token);
                Assert.True(read > 0);
                total += read;
            }

            return Encoding.UTF8.GetString(buffer, 0, total);
        }

        [Fact]
        public async Task StartsAtHighestListedSegmentAndFollowsNewSegmentsThenEndsWhenProcessGone()
        {
            var ct = TestContext.Current.CancellationToken;
            Directory.CreateDirectory(_store.HlsDirectory(_streamId));
            WriteSegment(1, "AAA");
            WriteSegment(2, "BBB");
            WritePlaylist(1, 2);

            using var abort = new CancellationTokenSource();
            using var body = new LiveTsSegmentBody(
                _streamId,
                _store,
                abort.Token,
                processAlive: () => false,
                pollInterval: TimeSpan.FromMilliseconds(5));

            Assert.Equal("BBB", await ReadAllAsync(body, 3, ct));

            WriteSegment(3, "CCC");
            WritePlaylist(1, 2, 3);
            Assert.Equal("CCC", await ReadAllAsync(body, 3, ct));

            Assert.Equal(0, await body.ReadAsync(new byte[8], ct));
        }

        [Fact]
        public async Task SkipsForwardWhenOldSegmentsRotatedAway()
        {
            var ct = TestContext.Current.CancellationToken;
            Directory.CreateDirectory(_store.HlsDirectory(_streamId));
            WriteSegment(1, "AAA");
            WriteSegment(2, "BBB");
            WritePlaylist(1, 2);

            using var abort = new CancellationTokenSource();
            using var body = new LiveTsSegmentBody(
                _streamId,
                _store,
                abort.Token,
                processAlive: () => false,
                pollInterval: TimeSpan.FromMilliseconds(5));

            Assert.Equal("BBB", await ReadAllAsync(body, 3, ct));

            // Rotation deleted 3 before a client could read it: the playlist lists 4 only.
            WriteSegment(4, "DDD");
            WritePlaylist(4);
            Assert.Equal("DDD", await ReadAllAsync(body, 3, ct));
            Assert.Equal(0, await body.ReadAsync(new byte[8], ct));
        }

        [Fact]
        public async Task AbortCancellationEndsTheBody()
        {
            var ct = TestContext.Current.CancellationToken;
            Directory.CreateDirectory(_store.HlsDirectory(_streamId));
            WriteSegment(1, "AAA");
            WritePlaylist(1);

            using var abort = new CancellationTokenSource();
            using var body = new LiveTsSegmentBody(
                _streamId,
                _store,
                abort.Token,
                processAlive: () => true,
                pollInterval: TimeSpan.FromMilliseconds(5));

            Assert.Equal("AAA", await ReadAllAsync(body, 3, ct));
            abort.Cancel();
            Assert.Equal(0, await body.ReadAsync(new byte[8], ct));
        }
    }
}
