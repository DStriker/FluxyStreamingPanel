using System.Text;
using Fluxy.Application.Playlists.Utils;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// The playlist attachment filename: service-name segment normalization, safe ASCII fallback
    /// and RFC 5987 display encoding, fallback on blank/unsafe names, length caps and unchanged
    /// identifier/slug/stream/extension segments.
    /// </summary>
    public sealed class PlaylistFileNameTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";

        [Fact]
        public void DefaultServiceNameBuildsTheDocumentedFilename()
        {
            var (display, ascii) = PlaylistFileName.Build(
                "Fluxy Streaming panel",
                PlaylistId,
                "m3u",
                "ts",
                ".m3u");

            Assert.Equal($"Fluxy-Streaming-panel-{PlaylistId}-m3u-ts.m3u", display);
            Assert.Equal(display, ascii);
        }

        [Fact]
        public void CustomAsciiServiceNamePreservesWordsAndCollapsesUnsafeRuns()
        {
            var (display, ascii) = PlaylistFileName.Build(
                "  My -- IPTV / Panel  ",
                PlaylistId,
                "enigma2_oe16",
                "hls",
                ".tv");

            Assert.Equal($"My-IPTV-Panel-{PlaylistId}-enigma2_oe16-hls.tv", display);
            Assert.Equal(display, ascii);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("///\\\"\r\n\t")]
        public void BlankOrPunctuationOnlyServiceNameFallsBackToFluxy(string? serviceName)
        {
            var (display, ascii) = PlaylistFileName.Build(
                serviceName,
                PlaylistId,
                "m3u",
                "ts",
                ".m3u");

            Assert.Equal($"fluxy-{PlaylistId}-m3u-ts.m3u", display);
            Assert.Equal(display, ascii);
        }

        [Fact]
        public void HeaderInjectionCharactersAreSanitizedOutOfBothSegments()
        {
            var (display, ascii) = PlaylistFileName.Build(
                "\"Panel\"\r\nX-Injected: 1\\../evil|*?<>",
                PlaylistId,
                "m3u",
                "ts",
                ".m3u");

            Assert.Equal($"Panel-X-Injected-1-evil-{PlaylistId}-m3u-ts.m3u", display);
            Assert.Equal(display, ascii);
            Assert.DoesNotContain("\"", display, StringComparison.Ordinal);
            Assert.DoesNotContain("\\", display, StringComparison.Ordinal);
            Assert.DoesNotContain("/", display, StringComparison.Ordinal);
            Assert.DoesNotContain("\r", display, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", display, StringComparison.Ordinal);
            Assert.DoesNotContain(":", display, StringComparison.Ordinal);
        }

        [Fact]
        public void CyrillicServiceNameKeepsDisplayAndFallsBackAsciiToFluxy()
        {
            var (display, ascii) = PlaylistFileName.Build("Мой Сервис", PlaylistId, "m3u", "ts", ".m3u");

            Assert.Equal($"Мой-Сервис-{PlaylistId}-m3u-ts.m3u", display);
            Assert.Equal($"fluxy-{PlaylistId}-m3u-ts.m3u", ascii);
        }

        [Fact]
        public void MixedNameKeepsAsciiWordsInTheFallbackSegment()
        {
            var (display, ascii) = PlaylistFileName.Build(
                "Мой Fluxy Панель",
                PlaylistId,
                "m3u",
                "ts",
                ".m3u");

            Assert.Equal($"Мой-Fluxy-Панель-{PlaylistId}-m3u-ts.m3u", display);
            Assert.Equal($"Fluxy-{PlaylistId}-m3u-ts.m3u", ascii);
        }

        [Fact]
        public void ContentDispositionCarriesAsciiFallbackAndRfc5987DisplayFilename()
        {
            var (display, ascii) = PlaylistFileName.Build("Мой Сервис", PlaylistId, "m3u", "ts", ".m3u");

            var header = PlaylistFileName.ContentDisposition(display, ascii);

            Assert.Equal(
                "attachment; filename=\"fluxy-" + PlaylistId + "-m3u-ts.m3u\"; " +
                "filename*=UTF-8''%D0%9C%D0%BE%D0%B9-%D0%A1%D0%B5%D1%80%D0%B2%D0%B8%D1%81-" +
                PlaylistId + "-m3u-ts.m3u",
                header);
            Assert.All(header, character => Assert.InRange(character, '\u0020', '\u007E'));
        }

        [Fact]
        public void Rfc5987EncodingEscapesSpacesQuotesAndPercentButKeepsAttrChars()
        {
            Assert.Equal("a%20b%27%28%29%2A%25-._~", PlaylistFileName.EncodeRfc5987("a b'()*%-._~"));
        }

        [Theory]
        [InlineData('A', 60)]
        [InlineData('Ж', 60)]
        public void OversizedServiceNameIsTruncatedByScalarLengthAndUtf8Bytes(char fill, int expectedLength)
        {
            var (display, ascii) = PlaylistFileName.Build(new string(fill, 200), PlaylistId, "m3u", "ts", ".m3u");
            var segment = display[..display.IndexOf('-')];

            Assert.Equal(expectedLength, segment.Length);
            Assert.InRange(
                Encoding.UTF8.GetByteCount(segment),
                1,
                PlaylistFileName.ServiceSegmentMaxUtf8Bytes);
            Assert.StartsWith($"{segment}-{PlaylistId}-m3u-ts.m3u", display, StringComparison.Ordinal);
            Assert.Matches("^[A-Za-z0-9-]+$", ascii[..ascii.IndexOf('-')]);
            Assert.True(ascii[..ascii.IndexOf('-')].Length <= PlaylistFileName.ServiceSegmentMaxLength);
        }

        [Fact]
        public void TruncationNeverLeavesATrailingSeparator()
        {
            var serviceName = new string('a', 59) + " tail";

            var (display, _) = PlaylistFileName.Build(serviceName, PlaylistId, "m3u", "ts", ".m3u");
            var segment = display[..display.IndexOf('-')];

            Assert.Equal(59, segment.Length);
            Assert.DoesNotContain("-", segment, StringComparison.Ordinal);
        }

        [Fact]
        public void IdentifierSlugStreamTypeAndCatalogExtensionArePreservedVerbatim()
        {
            foreach (var (slug, stream, extension) in new[]
                     {
                         ("m3u", "ts", ".m3u"),
                         ("starlive_v5", "hls", ".json"),
                         ("octagon", "ts", ".feed"),
                         ("ipset_cfg", "ts", ".cfg")
                     })
            {
                var (display, ascii) = PlaylistFileName.Build(
                    "Service",
                    PlaylistId,
                    slug,
                    stream,
                    extension);

                Assert.EndsWith($"Service-{PlaylistId}-{slug}-{stream}{extension}", display, StringComparison.Ordinal);
                Assert.EndsWith($"Service-{PlaylistId}-{slug}-{stream}{extension}", ascii, StringComparison.Ordinal);
            }
        }
    }
}
