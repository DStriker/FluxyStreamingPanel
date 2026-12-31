namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// Bounds and fixed policy values of the on-demand stream relay.
    /// </summary>
    public static class RelayLimits
    {
        /// <summary>Name of the named <c>HttpClient</c> used to fetch upstream sources.</summary>
        public const string HttpClientName = "StreamRelay";

        /// <summary>How long one source has to answer with response headers.</summary>
        public static readonly TimeSpan SourceResponseTimeout = TimeSpan.FromSeconds(10);

        /// <summary>Most upstream redirects followed for one source.</summary>
        public const int MaxRedirectHops = 3;

        /// <summary>The fixed outbound user agent; no client user agent is forwarded.</summary>
        public const string OutboundUserAgent = "FluxyRelay/1.0";

        /// <summary>Buffer size used when copying source bytes to the client.</summary>
        public const int CopyBufferSize = 81920;

        /// <summary>Media type used when a source carries no valid content type.</summary>
        public const string DefaultContentType = "application/octet-stream";

        /// <summary>The generic description recorded when a stream request is refused.</summary>
        public const string FailureDescription = "The requested stream is not available.";
    }
}
