using System.IO.Compression;
using System.Text;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The archive reader: magic-byte format detection, gzip and single-entry zip unpacking
    /// under the decompressed cap, strict decoding, and every refusal as an outcome.
    /// </summary>
    public sealed class EpgSourceArchiveReaderTests
    {
        private const long Cap = 1024 * 1024;

        private const string SampleXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><tv><programme start=\"20260101000000\" " +
            "stop=\"20260101010000\" channel=\"ch\"><title>Show</title></programme></tv>";

        [Fact]
        public async Task PlainUtf8XmlIsDecodedAsIs()
        {
            var outcome = await ReadAsync(Encoding.UTF8.GetBytes(SampleXml));

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);
            Assert.Null(outcome.Failure);
        }

        [Fact]
        public async Task GZipBodyIsUnpackedAndDecoded()
        {
            var outcome = await ReadAsync(GZip(Encoding.UTF8.GetBytes(SampleXml)));

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);
        }

        [Fact]
        public async Task SingleXmlZipIsUnpackedAndDecoded()
        {
            var outcome = await ReadAsync(Zip(("guide.xml", Encoding.UTF8.GetBytes(SampleXml))));

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);
        }

        [Fact]
        public async Task AnEmptyPayloadIsItsOwnFailure()
        {
            var outcome = await ReadAsync([]);

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.EmptyPayload, outcome.Failure);
        }

        [Fact]
        public async Task EmptyZipIsRefusedAsAnInvalidArchive()
        {
            var outcome = await ReadAsync(Zip());

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidArchive, outcome.Failure);
        }

        [Fact]
        public async Task AZipWithTwoEntriesIsRefused()
        {
            var outcome = await ReadAsync(Zip(
                ("one.xml", Encoding.UTF8.GetBytes("<tv/>")),
                ("two.xml", Encoding.UTF8.GetBytes("<tv/>"))));

            Assert.Equal(EpgRefreshFailure.InvalidArchive, outcome.Failure);
        }

        [Fact]
        public async Task ZipDirectoryNonXmlAndNestedArchiveEntriesAreRefused()
        {
            var directory = await ReadAsync(Zip(("folder/", [])));
            Assert.Equal(EpgRefreshFailure.InvalidArchive, directory.Failure);

            var text = await ReadAsync(Zip(("guide.txt", Encoding.UTF8.GetBytes("<tv/>"))));
            Assert.Equal(EpgRefreshFailure.InvalidArchive, text.Failure);

            var nested = await ReadAsync(Zip(("guide.zip", GZip(Encoding.UTF8.GetBytes("<tv/>")))));
            Assert.Equal(EpgRefreshFailure.InvalidArchive, nested.Failure);
        }

        [Fact]
        public async Task CorruptOrTruncatedArchivesAreRefused()
        {
            var gzipBytes = GZip(Encoding.UTF8.GetBytes(SampleXml));
            var truncatedGzip = gzipBytes[..(gzipBytes.Length / 2)];

            var corruptGzip = await ReadAsync(truncatedGzip);
            Assert.Equal(EpgRefreshFailure.InvalidArchive, corruptGzip.Failure);

            var garbageGzip = await ReadAsync([0x1F, 0x8B, 0x08, 0x00, 0xFF, 0xFF, 0x00]);
            Assert.Equal(EpgRefreshFailure.InvalidArchive, garbageGzip.Failure);

            var zipBytes = Zip(("guide.xml", Encoding.UTF8.GetBytes(SampleXml)));
            var truncatedZip = await ReadAsync(zipBytes[..(zipBytes.Length / 2)]);

            Assert.Equal(EpgRefreshFailure.InvalidArchive, truncatedZip.Failure);
        }

        [Fact]
        public async Task ADecompressedPayloadOverTheCapIsRefused()
        {
            var payload = Encoding.UTF8.GetBytes(new string('a', 4096));

            var gzipOutcome = await ReadAsync(GZip(payload), maxDecompressed: 64);
            Assert.Equal(EpgRefreshFailure.DecompressedTooLarge, gzipOutcome.Failure);

            var zipOutcome = await ReadAsync(Zip(("guide.xml", payload)), maxDecompressed: 64);
            Assert.Equal(EpgRefreshFailure.DecompressedTooLarge, zipOutcome.Failure);

            var plainOutcome = await ReadAsync(payload, maxDecompressed: 64);
            Assert.Equal(EpgRefreshFailure.DecompressedTooLarge, plainOutcome.Failure);
        }

        [Fact]
        public async Task AUtf8BomIsAcceptedAndStrippedFromTheDecodedText()
        {
            var bytes = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(SampleXml))
                .ToArray();

            var outcome = await ReadAsync(bytes);

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Utf16WithBomAndDeclarationIsDecoded(bool bigEndian)
        {
            var text = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><tv><programme start=\"20260101000000\" " +
                "stop=\"20260101010000\" channel=\"ch\"><title>Привет</title></programme></tv>";
            var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true, throwOnInvalidBytes: true);

            var outcome = await ReadAsync(encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());

            Assert.True(outcome.Succeeded);
            Assert.Equal(text, outcome.Xml);
        }

        [Fact]
        public async Task Utf32WithBomAndDeclarationIsDecoded()
        {
            var text = "<?xml version=\"1.0\" encoding=\"UTF-32\"?><tv><programme start=\"20260101000000\" " +
                "stop=\"20260101010000\" channel=\"ch\"><title>Show</title></programme></tv>";
            var encoding = new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true);

            var outcome = await ReadAsync(encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());

            Assert.True(outcome.Succeeded);
            Assert.Equal(text, outcome.Xml);
        }

        [Fact]
        public async Task ALatin1DeclarationDecodesTheDeclaredBytes()
        {
            var text = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><tv><programme " +
                "start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>café</title></programme></tv>";

            var outcome = await ReadAsync(Encoding.Latin1.GetBytes(text));

            Assert.True(outcome.Succeeded);
            Assert.Equal(text, outcome.Xml);
        }

        [Fact]
        public async Task AnUnsupportedDeclaredEncodingFailsTheWholeSource()
        {
            var text = "<?xml version=\"1.0\" encoding=\"x-unsupported-encoding\"?><tv/>";

            var outcome = await ReadAsync(Encoding.UTF8.GetBytes(text));

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, outcome.Failure);
        }

        [Fact]
        public async Task DeclaredWindows1251DecodesCyrillicStrictly()
        {
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding("windows-1251")
                ?? throw new InvalidOperationException("windows-1251 unavailable.");
            var text = "<?xml version=\"1.0\" encoding=\"windows-1251\"?><tv><programme " +
                "start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>Привет</title><desc lang=\"ru\">Новости дня</desc></programme></tv>";

            var outcome = await ReadAsync(encoding.GetBytes(text));

            Assert.True(outcome.Succeeded);
            Assert.Equal(text, outcome.Xml);
            Assert.Contains("Привет", outcome.Xml);
            Assert.Contains("Новости дня", outcome.Xml);
        }

        [Fact]
        public async Task DeclaredWindows1252DecodesItsCharactersStrictly()
        {
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding("windows-1252")
                ?? throw new InvalidOperationException("windows-1252 unavailable.");
            var text = "<?xml version=\"1.0\" encoding=\"windows-1252\"?><tv><programme " +
                "start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>café — €</title></programme></tv>";

            var outcome = await ReadAsync(encoding.GetBytes(text));

            Assert.True(outcome.Succeeded);
            Assert.Equal(text, outcome.Xml);
        }

        [Fact]
        public async Task InvalidUtf8BytesFailTheWholeSource()
        {
            var bytes = new byte[] { (byte)'<', (byte)'t', (byte)'v', (byte)'>', 0xFF, 0xFE, (byte)'<' };

            var outcome = await ReadAsync(bytes);

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, outcome.Failure);
        }

        private static async Task<Fluxy.Core.Epg.Outcomes.EpgSourceFetchOutcome> ReadAsync(
            byte[] payload,
            long maxDecompressed = Cap)
            => await EpgSourceArchiveReader.ReadAsync(
                payload,
                maxDecompressed,
                TestContext.Current.CancellationToken);

        private static byte[] GZip(byte[] payload)
        {
            using var output = new MemoryStream();

            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(payload);
            }

            return output.ToArray();
        }

        private static byte[] Zip(params (string Name, byte[] Content)[] entries)
        {
            using var output = new MemoryStream();

            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, content) in entries)
                {
                    var entry = archive.CreateEntry(name);

                    using var stream = entry.Open();
                    stream.Write(content);
                }
            }

            return output.ToArray();
        }
    }
}
