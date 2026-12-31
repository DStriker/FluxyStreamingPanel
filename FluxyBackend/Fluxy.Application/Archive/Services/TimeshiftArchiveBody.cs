using Fluxy.Application.Archive.Utils;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Forward-only archive response body mapping logical reads across the ordered selected chunk
    /// slices of one or more archive files, with lazy open/close and shared deletion-tolerant
    /// read-only access.
    /// </summary>
    /// <remarks>
    /// Missing or short files throw mid-stream; the controller catches after headers have been
    /// sent, logs the error type only and disposes the session to end the connection row. No path
    /// comes from the request: every slice was derived and validated server-side before the body
    /// was created.
    /// </remarks>
    public sealed class TimeshiftArchiveBody : Stream
    {
        private readonly ArchiveByteSlice[] _slices;
        private int _sliceIndex;
        private long _sliceOffset;
        private long _remaining;
        private FileStream? _current;
        private bool _disposed;

        /// <summary>
        /// Initializes a new body over the ordered logical slices.
        /// </summary>
        /// <param name="slices">Ordered media slices forming the logical byte sequence.</param>
        /// <param name="startOffset">Logical byte offset the response starts at.</param>
        /// <param name="contentLength">Number of logical bytes to deliver.</param>
        public TimeshiftArchiveBody(
            IReadOnlyList<ArchiveByteSlice> slices,
            long startOffset,
            long contentLength)
        {
            ArgumentNullException.ThrowIfNull(slices);

            if (slices.Count == 0)
            {
                throw new ArgumentException("At least one archive slice is required.", nameof(slices));
            }

            long total;

            try
            {
                total = 0;

                foreach (var slice in slices)
                {
                    if (string.IsNullOrWhiteSpace(slice.FilePath)
                        || slice.ByteOffset < 0
                        || slice.ByteLength <= 0)
                    {
                        throw new ArgumentException("An archive slice has invalid bounds.", nameof(slices));
                    }

                    total = checked(total + slice.ByteLength);
                }
            }
            catch (OverflowException)
            {
                throw new ArgumentException("The archive slices exceed the supported byte range.", nameof(slices));
            }

            if (startOffset < 0
                || contentLength < 0
                || startOffset > total
                || contentLength > total - startOffset)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(contentLength),
                    "The requested range lies outside the logical archive stream.");
            }

            _slices = slices.ToArray();
            _sliceIndex = 0;
            _sliceOffset = startOffset;
            _remaining = contentLength;
            _ = total;

            while (_sliceIndex < _slices.Length && _sliceOffset >= _slices[_sliceIndex].ByteLength)
            {
                _sliceOffset -= _slices[_sliceIndex].ByteLength;
                _sliceIndex++;
            }
        }

        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc />
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public override void Flush()
        {
        }

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public override void SetLength(long value)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        /// <inheritdoc />
        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0)
            {
                return 0;
            }

            var temp = new byte[buffer.Length];
            var read = ReadAsync(temp, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            temp.AsSpan(0, read).CopyTo(buffer);
            return read;
        }

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_remaining <= 0 || buffer.Length == 0)
            {
                return 0;
            }

            while (true)
            {
                if (_sliceIndex >= _slices.Length)
                {
                    throw new IOException("The archive media ended before its logical length.");
                }

                var slice = _slices[_sliceIndex];
                var sliceRemaining = slice.ByteLength - _sliceOffset;

                if (sliceRemaining <= 0)
                {
                    CloseCurrent();
                    _sliceIndex++;
                    _sliceOffset = 0;
                    continue;
                }

                EnsureOpen(slice);

                var wanted = (int)Math.Min(buffer.Length, Math.Min(sliceRemaining, _remaining));
                var read = await _current!.ReadAsync(buffer[..wanted], cancellationToken);

                if (read == 0)
                {
                    throw new IOException("The archive media slice ended before its manifest length.");
                }

                _sliceOffset += read;
                _remaining -= read;

                if (_sliceOffset >= slice.ByteLength)
                {
                    CloseCurrent();
                    _sliceIndex++;
                    _sliceOffset = 0;
                }

                return read;
            }
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                CloseCurrent();
            }

            base.Dispose(disposing);
        }

        private void EnsureOpen(ArchiveByteSlice slice)
        {
            if (_current is not null)
            {
                return;
            }

            long expected;

            try
            {
                expected = checked(slice.ByteOffset + slice.ByteLength);
            }
            catch (OverflowException)
            {
                throw new IOException("The archive slice bounds are invalid.");
            }

            var stream = new FileStream(
                slice.FilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            try
            {
                if (stream.Length < expected)
                {
                    throw new IOException("The archive media file is shorter than its manifest length.");
                }

                stream.Seek(slice.ByteOffset + _sliceOffset, SeekOrigin.Begin);
                _current = stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private void CloseCurrent()
        {
            if (_current is null)
            {
                return;
            }

            try
            {
                _current.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
            }

            _current = null;
        }
    }
}
