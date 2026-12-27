using Fluxy.Core.Epg.Enums;

namespace Fluxy.Core.Epg.Utils
{
    /// <summary>
    /// The stable wire codes for <see cref="EpgRefreshFailure"/> values.
    /// </summary>
    /// <remarks>
    /// The codes are the contract a client branches on and translates; the enum member names are
    /// an implementation detail and never travel on the wire. Each member maps explicitly so
    /// renaming or reordering the enum cannot change what an operator sees, and the default arm
    /// throws for a value outside the enum rather than inventing a code. There is no localization
    /// here: the client translates each code, while the server's own logs keep using the category
    /// names.
    /// </remarks>
    public static class EpgRefreshFailureCodes
    {
        /// <summary>The stable wire code for <paramref name="failure"/>.</summary>
        /// <param name="failure">The failure category to name.</param>
        /// <returns>The <c>epg_refresh_*</c> wire code.</returns>
        public static string WireName(EpgRefreshFailure failure) => failure switch
        {
            EpgRefreshFailure.InvalidUrl => "epg_refresh_invalid_url",
            EpgRefreshFailure.BlockedTarget => "epg_refresh_blocked_target",
            EpgRefreshFailure.UnresolvableTarget => "epg_refresh_unresolvable_target",
            EpgRefreshFailure.HttpFailure => "epg_refresh_http_failure",
            EpgRefreshFailure.NetworkFailure => "epg_refresh_network_failure",
            EpgRefreshFailure.Timeout => "epg_refresh_timeout",
            EpgRefreshFailure.UnsupportedContentEncoding =>
                "epg_refresh_unsupported_content_encoding",
            EpgRefreshFailure.DownloadTooLarge => "epg_refresh_download_too_large",
            EpgRefreshFailure.EmptyPayload => "epg_refresh_empty_payload",
            EpgRefreshFailure.InvalidArchive => "epg_refresh_invalid_archive",
            EpgRefreshFailure.DecompressedTooLarge => "epg_refresh_decompressed_too_large",
            EpgRefreshFailure.InvalidXml => "epg_refresh_invalid_xml",
            EpgRefreshFailure.TooManyProgrammes => "epg_refresh_too_many_programmes",
            EpgRefreshFailure.PersistenceFailed => "epg_refresh_persistence_failed",
            EpgRefreshFailure.Unexpected => "epg_refresh_unexpected",
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure),
                failure,
                "Unknown programme guide refresh failure category.")
        };
    }
}
