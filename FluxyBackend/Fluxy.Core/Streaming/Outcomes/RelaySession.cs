namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// One live relay response: the validated response headers, the body stream and the cleanup
    /// that ends the connection row and releases the upstream source.
    /// </summary>
    /// <remarks>
    /// The controller copies <see cref="Body"/> to the HTTP response and disposes the session in
    /// a <c>finally</c>. Disposal closes the body, unregisters the in-process relay token and
    /// stamps <c>ended_at</c> through the independent cleanup path, so a client abort still
    /// closes the row. The session is created only after a source has answered and the connection
    /// row is already committed.
    /// </remarks>
    public sealed class RelaySession : IAsyncDisposable
    {
        private readonly Func<ValueTask> _dispose;

        /// <summary>
        /// Initializes a new instance of the <see cref="RelaySession"/> class.
        /// </summary>
        /// <param name="body">Stream the response bytes are read from.</param>
        /// <param name="abortToken">Token cancelled when the client aborts or reset cancels the relay.</param>
        /// <param name="dispose">Cleanup run once when the session is disposed.</param>
        /// <param name="statusCode">HTTP status code of the answer (200 or 206).</param>
        /// <param name="contentType">Validated content type.</param>
        /// <param name="contentLength">Known response body length, or null for a chunked live body.</param>
        /// <param name="contentRange">Validated <c>Content-Range</c> for a 206 answer.</param>
        /// <param name="acceptRanges">Whether <c>Accept-Ranges: bytes</c> must be sent.</param>
        public RelaySession(
            Stream body,
            CancellationToken abortToken,
            Func<ValueTask> dispose,
            int statusCode = 200,
            string? contentType = null,
            long? contentLength = null,
            string? contentRange = null,
            bool acceptRanges = false)
        {
            Body = body;
            AbortToken = abortToken;
            _dispose = dispose;
            StatusCode = statusCode;
            ContentType = contentType;
            ContentLength = contentLength;
            ContentRange = contentRange;
            AcceptRanges = acceptRanges;
        }

        /// <summary>Stream the response bytes are read from.</summary>
        public Stream Body { get; }

        /// <summary>Token cancelled by client abort or a reset-all request.</summary>
        public CancellationToken AbortToken { get; }

        /// <summary>HTTP status code of the answer, 200 or 206.</summary>
        public int StatusCode { get; }

        /// <summary>Validated content type to send.</summary>
        public string? ContentType { get; }

        /// <summary>Known body length, or null when the response is streamed without one.</summary>
        public long? ContentLength { get; }

        /// <summary>Validated <c>Content-Range</c> header for a 206 answer.</summary>
        public string? ContentRange { get; }

        /// <summary>Whether the response carries <c>Accept-Ranges: bytes</c>.</summary>
        public bool AcceptRanges { get; }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => _dispose();
    }
}
