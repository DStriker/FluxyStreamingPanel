using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// The logical archive response body across multiple slices, offsets, short files and disposal.
    /// </summary>
    public sealed class TimeshiftArchiveBodyTests : IDisposable
    {
        private readonly string _root;

        public TimeshiftArchiveBodyTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-body-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task ReadsConcatenatedSlicesAcrossFilesFromLogicalOffset()
        {
            var first = Path.Combine(_root, "a.ts");
            var second = Path.Combine(_root, "b.ts");
            File.WriteAllBytes(first, "abcdef"u8.ToArray());
            File.WriteAllBytes(second, "12345"u8.ToArray());

            await using var body = new TimeshiftArchiveBody(
                [
                    new ArchiveByteSlice { FilePath = first, ByteOffset = 1, ByteLength = 4 },
                    new ArchiveByteSlice { FilePath = second, ByteOffset = 0, ByteLength = 4 }
                ],
                startOffset: 2,
                contentLength: 5);

            using var memory = new MemoryStream();
            await body.CopyToAsync(memory, TestContext.Current.CancellationToken);
            Assert.Equal("de123", System.Text.Encoding.ASCII.GetString(memory.ToArray()));
        }

        [Fact]
        public async Task ShortOrMissingFileThrowsMidStream()
        {
            var shortFile = Path.Combine(_root, "short.ts");
            File.WriteAllBytes(shortFile, "abc"u8.ToArray());

            await using (var body = new TimeshiftArchiveBody(
                [new ArchiveByteSlice { FilePath = shortFile, ByteOffset = 0, ByteLength = 5 }],
                0,
                5))
            {
                await Assert.ThrowsAsync<IOException>(async () =>
                    await body.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken));
            }

            await using (var missing = new TimeshiftArchiveBody(
                [new ArchiveByteSlice { FilePath = Path.Combine(_root, "gone.ts"), ByteOffset = 0, ByteLength = 3 }],
                0,
                3))
            {
                await Assert.ThrowsAsync<FileNotFoundException>(async () =>
                    await missing.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken));
            }
        }

        [Fact]
        public void SynchronousSpanReadCopiesBytesIntoCallerSpan()
        {
            var file = Path.Combine(_root, "sync.ts");
            File.WriteAllBytes(file, "abcdef"u8.ToArray());
            using var body = new TimeshiftArchiveBody(
                [new ArchiveByteSlice { FilePath = file, ByteOffset = 1, ByteLength = 4 }],
                startOffset: 0,
                contentLength: 4);

            var buffer = new byte[4];
            var read = body.Read(buffer.AsSpan());

            Assert.Equal(4, read);
            Assert.Equal("bcde", System.Text.Encoding.ASCII.GetString(buffer));
            Assert.Equal(0, body.Read(buffer.AsSpan()));
        }

        [Fact]
        public void InvalidBoundsAreRefused()
        {
            var slice = new ArchiveByteSlice { FilePath = Path.Combine(_root, "a.ts"), ByteOffset = 0, ByteLength = 4 };

            Assert.Throws<ArgumentOutOfRangeException>(() => new TimeshiftArchiveBody([slice], 0, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TimeshiftArchiveBody([slice], -1, 1));
            Assert.Throws<ArgumentException>(() => new TimeshiftArchiveBody([], 0, 1));
        }
    }
}
