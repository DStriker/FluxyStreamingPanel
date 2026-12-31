using System.Globalization;

namespace Fluxy.Application.Streaming.Services{
    /// <summary>
    /// One live growing MPEG-TS body assembled from a generated stream's HLS segment files.
    /// </summary>
    /// <remarks>
    /// Starts at the highest segment listed at open, copies it from byte zero and then follows
    /// subsequent segments in sequence. It polls the playlist for newly listed complete segments
    /// and skips forward when old segments have been deleted by the HLS rotation. It ends when
    /// the client aborts, reset/stop cancels the linked token, or no new segment appears while
    /// the stream process is gone.
    /// </remarks>
    public sealed class LiveTsSegmentBody : Stream
    {
        private readonly Guid _streamId;
        private readonly StreamOutputStore _store;
        private readonly CancellationToken _abortToken;
        private readonly Func<bool> _processAlive;
        private readonly TimeSpan _pollInterval;
        private FileStream? _current;
        private int _nextNumber;
        private bool _initialized;
        private bool _ended;

        /// <summary>
        /// Initializes a new instance of the <see cref="LiveTsSegmentBody"/> class.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="store">Output store resolving safe segment files.</param>
        /// <param name="abortToken">Token cancelled on client abort, reset or stream stop/exit.</param>
        /// <param name="processAlive">Optional predicate reporting whether the stream process is alive.</param>
        /// <param name="pollInterval">How long to wait between new-segment polls.</param>
        public LiveTsSegmentBody(
            Guid streamId,
            StreamOutputStore store,
            CancellationToken abortToken,
            Func<bool>? processAlive = null,
            TimeSpan? pollInterval = null)
        {
            _streamId = streamId;
            _store = store;
            _abortToken = abortToken;
            _processAlive = processAlive ?? (() => true);
            _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(100);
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
        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0)
            {
                return 0;
            }

            if (_ended || _abortToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
            {
                return 0;
            }

            if (!_initialized)
            {
                _initialized = true;

                var playlist = await _store.ReadPlaylistAsync(_streamId, cancellationToken);
                var numbers = _store.ExtractSegmentNumbers(playlist);

                if (numbers.Count > 0)
                {
                    // Start at the highest segment listed at open, not the lowest.
                    _nextNumber = numbers.Max();
                }
            }

            while (true)
            {
                if (_abortToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
                {
                    return 0;
                }

                if (_current is null)
                {
                    var opened = await OpenNextAsync(cancellationToken);

                    if (!opened)
                    {
                        _ended = true;
                        return 0;
                    }
                }

                var read = await _current!.ReadAsync(buffer, cancellationToken);

                if (read > 0)
                {
                    return read;
                }

                await _current.DisposeAsync();
                _current = null;
                _nextNumber++;
            }
        }

        /// <inheritdoc />
        public override void Flush()
        {
        }

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _current?.Dispose();
                _current = null;
            }

            base.Dispose(disposing);
        }

        private async Task<bool> OpenNextAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                if (_abortToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
                {
                    return false;
                }

                var playlist = await _store.ReadPlaylistAsync(_streamId, cancellationToken);

                if (playlist is not null)
                {
                    var numbers = _store.ExtractSegmentNumbers(playlist);
                    var chosen = numbers.Where(number => number >= _nextNumber).Cast<int?>().Min();

                    if (chosen is { } number)
                    {
                        var name = StreamOutputStore.SegmentName(number);

                        if (_store.TryResolveSegment(_streamId, name, out var path))
                        {
                            try
                            {
                                var stream = StreamOutputStore.OpenSegmentRead(path);
                                _nextNumber = number;
                                _current = stream;
                                return true;
                            }
                            catch (Exception exception) when (exception is IOException
                                or UnauthorizedAccessException
                                or NotSupportedException)
                            {
                                // The segment rotated away between listing and opening; retry.
                            }
                        }
                    }
                }

                if (!_processAlive() || _abortToken.IsCancellationRequested)
                {
                    return false;
                }

                try
                {
                    await Task.Delay(_pollInterval, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
        }
    }
}
