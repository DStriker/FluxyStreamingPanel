using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The stable wire-code table for every <see cref="EpgRefreshFailure"/>: exact strings,
    /// unique, prefixed, and never an enum member name.
    /// </summary>
    public sealed class EpgRefreshFailureCodesTests
    {
        private static readonly (EpgRefreshFailure Failure, string Code)[] Expected =
        [
            (EpgRefreshFailure.InvalidUrl, "epg_refresh_invalid_url"),
            (EpgRefreshFailure.BlockedTarget, "epg_refresh_blocked_target"),
            (EpgRefreshFailure.UnresolvableTarget, "epg_refresh_unresolvable_target"),
            (EpgRefreshFailure.HttpFailure, "epg_refresh_http_failure"),
            (EpgRefreshFailure.NetworkFailure, "epg_refresh_network_failure"),
            (EpgRefreshFailure.Timeout, "epg_refresh_timeout"),
            (EpgRefreshFailure.UnsupportedContentEncoding,
                "epg_refresh_unsupported_content_encoding"),
            (EpgRefreshFailure.DownloadTooLarge, "epg_refresh_download_too_large"),
            (EpgRefreshFailure.EmptyPayload, "epg_refresh_empty_payload"),
            (EpgRefreshFailure.InvalidArchive, "epg_refresh_invalid_archive"),
            (EpgRefreshFailure.DecompressedTooLarge, "epg_refresh_decompressed_too_large"),
            (EpgRefreshFailure.InvalidXml, "epg_refresh_invalid_xml"),
            (EpgRefreshFailure.TooManyProgrammes, "epg_refresh_too_many_programmes"),
            (EpgRefreshFailure.PersistenceFailed, "epg_refresh_persistence_failed"),
            (EpgRefreshFailure.Unexpected, "epg_refresh_unexpected")
        ];

        [Fact]
        public void EveryFailureMapsToItsExactStableWireCode()
        {
            var members = Enum.GetValues<EpgRefreshFailure>();

            Assert.Equal(Expected.Length, members.Length);
            Assert.Equal(
                Expected.Select(pair => pair.Failure).Order(),
                members.Order());

            foreach (var (failure, expectedCode) in Expected)
            {
                Assert.Equal(expectedCode, EpgRefreshFailureCodes.WireName(failure));
            }
        }

        [Fact]
        public void WireCodesAreUniquePrefixedAndNeverTheEnumMemberName()
        {
            var codes = Expected.Select(pair => pair.Code).ToArray();

            Assert.Equal(codes.Length, codes.Distinct(StringComparer.Ordinal).Count());
            Assert.All(codes, code => Assert.StartsWith("epg_refresh_", code, StringComparison.Ordinal));

            foreach (var (failure, code) in Expected)
            {
                Assert.NotEqual(failure.ToString(), code);
            }
        }

        [Fact]
        public void AnUnknownFailureValueThrowsRatherThanInventingACode()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => EpgRefreshFailureCodes.WireName((EpgRefreshFailure)999));
        }
    }
}
