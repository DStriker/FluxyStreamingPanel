using Fluxy.Core.Epg.Utils;

namespace Fluxy.Core.Epg.Enums
{
    /// <summary>
    /// Why one refresh of a programme guide source could not be completed.
    /// </summary>
    /// <remarks>
    /// The categories are what the refresh service logs, what a unit test branches on and the
    /// safe category a failed source carries on the manual reload's <c>failedSources</c> list.
    /// Each distinct refusal keeps its own member: a blocked target and a failed HTTP status are
    /// not the same fact about a source, and collapsing them would make both the log and the
    /// operator's failure list unable to tell which of the two to fix. The wire codes are owned
    /// by <see cref="EpgRefreshFailureCodes"/> and are mapped explicitly, never derived from
    /// member names.
    /// </remarks>
    public enum EpgRefreshFailure
    {
        /// <summary>The configured address is not an absolute http(s) URL.</summary>
        InvalidUrl,

        /// <summary>The resolved target address is in a range the fetcher refuses to reach.</summary>
        BlockedTarget,

        /// <summary>The host name could not be resolved to an address.</summary>
        UnresolvableTarget,

        /// <summary>The response carried a status other than 2xx, including a redirect.</summary>
        HttpFailure,

        /// <summary>The request failed at the network layer before a complete response arrived.</summary>
        NetworkFailure,

        /// <summary>The configured request timeout elapsed before the work finished.</summary>
        Timeout,

        /// <summary>The response declared a content encoding this fetcher does not accept.</summary>
        UnsupportedContentEncoding,

        /// <summary>The downloaded payload exceeded the configured byte cap.</summary>
        DownloadTooLarge,

        /// <summary>The source returned no bytes at all.</summary>
        EmptyPayload,

        /// <summary>The payload was recognised as a gzip or zip archive but could not be unpacked.</summary>
        InvalidArchive,

        /// <summary>The unpacked payload exceeded the configured decompressed byte cap.</summary>
        DecompressedTooLarge,

        /// <summary>The payload could not be decoded or parsed as XMLTV.</summary>
        InvalidXml,

        /// <summary>The document carried more programme elements than the configured cap.</summary>
        TooManyProgrammes,

        /// <summary>The parsed guide could not be written to the database.</summary>
        PersistenceFailed,

        /// <summary>An exception outside the classified paths ended the attempt.</summary>
        Unexpected
    }
}
