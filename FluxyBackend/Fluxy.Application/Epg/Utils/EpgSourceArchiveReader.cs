using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Outcomes;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// Unpacks and decodes one downloaded guide payload: plain XML, gzip or a single-entry XML
    /// zip, bounded by the decompressed byte cap.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The format is decided by magic bytes through <see cref="EpgSourcePayloadClassifier"/>,
    /// never by a response header or a content type: gzip starts <c>1F 8B</c>, zip starts
    /// <c>PK</c> followed by one of the three entry or directory signatures, and everything else
    /// is treated as plain XML. A truncated or corrupt archive is an outcome, not an exception.
    /// </para>
    /// <para>
    /// The decoded text is produced strictly: a byte-order mark or the XML declaration names
    /// the encoding, and UTF-8 is the default when neither does. UTF-8, UTF-16, UTF-32, ASCII
    /// and Latin-1 are built in; other declared legacy single-byte code pages (for example
    /// windows-1251 and windows-1252) are resolved directly through the runtime's
    /// <see cref="CodePagesEncodingProvider"/> without global registration, and every resolved
    /// encoding is wrapped with strict exception fallbacks. No encoding is guessed when neither
    /// a BOM nor a declaration names one, no HTTP charset is used, and any unknown declared
    /// encoding or bytes that do not decode fail the whole source as
    /// <see cref="EpgRefreshFailure.InvalidXml"/>.
    /// </para>
    /// </remarks>
    public static class EpgSourceArchiveReader
    {
        private const int BufferSize = 81_920;

        private static readonly Regex DeclarationEncodingPattern = new(
            "^\\uFEFF?\\s*<\\?xml\\b[^>]*?\\bencoding\\s*=\\s*(?:\"(?<enc>[^\"]+)\"|'(?<enc>[^']+)')",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly uint[] CrcTable = CreateCrcTable();

        /// <summary>
        /// Reads one downloaded payload into decoded XML text or a failure outcome.
        /// </summary>
        /// <param name="payload">Downloaded bytes.</param>
        /// <param name="maxDecompressedBytes">Largest decompressed payload accepted.</param>
        /// <param name="cancellationToken">Token applied to the decompression loops.</param>
        public static async Task<EpgSourceFetchOutcome> ReadAsync(
            byte[] payload,
            long maxDecompressedBytes,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (payload.Length == 0)
            {
                return Failed(EpgRefreshFailure.EmptyPayload);
            }

            var format = EpgSourcePayloadClassifier.Classify(payload);
            byte[] decompressed;

            if (format == EpgSourcePayloadFormat.GZip)
            {
                var unpacked = await ReadGZipAsync(payload, maxDecompressedBytes, cancellationToken);

                if (unpacked.Failure is { } failure)
                {
                    return Failed(failure);
                }

                decompressed = unpacked.Bytes!;
            }
            else if (format == EpgSourcePayloadFormat.Zip)
            {
                var unpacked = await ReadZipAsync(payload, maxDecompressedBytes, cancellationToken);

                if (unpacked.Failure is { } failure)
                {
                    return Failed(failure);
                }

                decompressed = unpacked.Bytes!;
            }
            else
            {
                // Defense in depth for direct callers: the fetcher normally enforces the same
                // MaxDecompressedBytes limit as the wire cap for plain XML before reaching here.
                if (payload.LongLength > maxDecompressedBytes)
                {
                    return Failed(EpgRefreshFailure.DecompressedTooLarge);
                }

                decompressed = payload;
            }

            cancellationToken.ThrowIfCancellationRequested();

            return TryDecode(decompressed, out var xml)
                ? new EpgSourceFetchOutcome { Succeeded = true, Xml = xml }
                : Failed(EpgRefreshFailure.InvalidXml);
        }

        private static EpgSourceFetchOutcome Failed(EpgRefreshFailure failure)
            => new() { Succeeded = false, Failure = failure };

        private static async Task<(byte[]? Bytes, EpgRefreshFailure? Failure)> ReadGZipAsync(
            byte[] payload,
            long maxDecompressedBytes,
            CancellationToken cancellationToken)
        {
            try
            {
                await using var source = new MemoryStream(payload, writable: false);
                await using var gzip = new GZipStream(source, CompressionMode.Decompress);

                var result = await ReadBoundedAsync(gzip, maxDecompressedBytes, cancellationToken);

                // GZipStream returns the bytes inflated so far when the input ends mid-member
                // instead of throwing, so the final member's trailer is checked explicitly. The
                // trailer's uncompressed size and CRC32 describe the tail of the combined output,
                // which also holds for concatenated members.
                if (result.Failure is null && !HasValidGZipTrailer(payload, result.Bytes!))
                {
                    return (null, EpgRefreshFailure.InvalidArchive);
                }

                return result;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException)
            {
                return (null, EpgRefreshFailure.InvalidArchive);
            }
        }

        /// <summary>
        /// Validates the last eight bytes of a gzip payload as the final member's CRC32 and
        /// uncompressed size against the tail of the decompressed output.
        /// </summary>
        private static bool HasValidGZipTrailer(byte[] payload, byte[] decompressed)
        {
            if (payload.Length < 18)
            {
                return false;
            }

            var trailer = payload.AsSpan(payload.Length - 8, 8);
            var expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(trailer[..4]);
            var expectedSize = BinaryPrimitives.ReadUInt32LittleEndian(trailer[4..]);

            if (expectedSize > (uint)decompressed.Length)
            {
                return false;
            }

            var tail = decompressed.AsSpan(decompressed.Length - (int)expectedSize, (int)expectedSize);

            return ComputeCrc32(tail) == expectedCrc;
        }

        private static uint ComputeCrc32(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;

            foreach (var value in data)
            {
                crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] CreateCrcTable()
        {
            var table = new uint[256];

            for (uint index = 0; index < table.Length; index++)
            {
                var value = index;

                for (var bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0
                        ? 0xEDB88320u ^ (value >> 1)
                        : value >> 1;
                }

                table[index] = value;
            }

            return table;
        }

        private static async Task<(byte[]? Bytes, EpgRefreshFailure? Failure)> ReadZipAsync(
            byte[] payload,
            long maxDecompressedBytes,
            CancellationToken cancellationToken)
        {
            try
            {
                await using var source = new MemoryStream(payload, writable: false);
                using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: false);

                if (archive.Entries.Count != 1)
                {
                    return (null, EpgRefreshFailure.InvalidArchive);
                }

                var entry = archive.Entries[0];

                // A directory entry has no Name and a trailing separator; it is not a file.
                if (string.IsNullOrEmpty(entry.Name)
                    || entry.FullName.EndsWith("/", StringComparison.Ordinal)
                    || entry.FullName.EndsWith("\\", StringComparison.Ordinal)
                    || !entry.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    return (null, EpgRefreshFailure.InvalidArchive);
                }

                await using var stream = entry.Open();

                return await ReadBoundedAsync(stream, maxDecompressedBytes, cancellationToken);
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                    or IOException
                    or NotSupportedException
                    or InvalidOperationException)
            {
                return (null, EpgRefreshFailure.InvalidArchive);
            }
        }

        /// <summary>
        /// Reads a stream into memory while enforcing the decompressed byte cap.
        /// </summary>
        private static async Task<(byte[]? Bytes, EpgRefreshFailure? Failure)> ReadBoundedAsync(
            Stream stream,
            long maxDecompressedBytes,
            CancellationToken cancellationToken)
        {
            using var output = new MemoryStream();
            var buffer = new byte[BufferSize];
            long total = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var read = await stream.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    break;
                }

                total += read;

                if (total > maxDecompressedBytes)
                {
                    return (null, EpgRefreshFailure.DecompressedTooLarge);
                }

                output.Write(buffer, 0, read);
            }

            return (output.ToArray(), null);
        }

        /// <summary>
        /// Decodes the decompressed payload strictly using its BOM or declared encoding.
        /// </summary>
        private static bool TryDecode(byte[] bytes, out string xml)
        {
            xml = string.Empty;

            if (bytes.Length == 0)
            {
                return false;
            }

            var (bomEncoding, bomLength) = DetectBom(bytes);
            var candidate = bomEncoding ?? DetectSniffedEncoding(bytes) ?? Encoding.UTF8;
            var declared = ReadDeclaredEncoding(bytes, bomLength, candidate);

            Encoding decoding;

            if (declared is null)
            {
                decoding = bomEncoding
                    ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            }
            else
            {
                var resolved = ResolveEncoding(declared, candidate);

                if (resolved is null)
                {
                    return false;
                }

                decoding = resolved;
            }

            // A BOM makes the runtime's decoder emit a leading U+FEFF marker; remove it so the
            // decoded text begins with the XML declaration or the root element.
            var skip = bomLength > 0 ? bomLength : 0;

            try
            {
                xml = decoding.GetString(bytes, skip, bytes.Length - skip);
            }
            catch (Exception exception) when (exception is DecoderFallbackException or ArgumentException)
            {
                return false;
            }

            if (xml.Length > 0 && xml[0] == '\uFEFF')
            {
                xml = xml[1..];
            }

            return xml.Length > 0;
        }

        private static (Encoding? Encoding, int Length) DetectBom(byte[] bytes)
        {
            if (bytes.Length >= 4
                && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                return (new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true), 4);
            }

            if (bytes.Length >= 4
                && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                return (new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true), 4);
            }

            if (bytes.Length >= 3
                && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return (new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), 3);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return (new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true), 2);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return (new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true), 2);
            }

            return (null, 0);
        }

        private static Encoding? DetectSniffedEncoding(byte[] bytes)
        {
            if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x00 && bytes[3] == 0x3C)
            {
                return new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);
            }

            if (bytes.Length >= 4 && bytes[0] == 0x3C && bytes[1] == 0x00 && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                return new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0x00 && bytes[1] == 0x3C)
            {
                return new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0x3C && bytes[1] == 0x00)
            {
                return new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
            }

            return null;
        }

        private static string? ReadDeclaredEncoding(byte[] bytes, int bomLength, Encoding candidate)
        {
            var prefixLength = Math.Min(bytes.Length, 1024);

            if (candidate.CodePage is 1201 or 1200)
            {
                prefixLength -= prefixLength % 2;
            }
            else if (candidate.CodePage is 12001 or 12000)
            {
                prefixLength -= prefixLength % 4;
            }

            if (prefixLength <= 0)
            {
                return null;
            }

            string prefix;

            try
            {
                // A lenient decoder is enough to read the declaration; strict validation happens
                // when the whole payload is decoded with the resolved encoding.
                prefix = Lenient(candidate).GetString(
                    bytes,
                    bomLength,
                    prefixLength - bomLength);
            }
            catch (ArgumentException)
            {
                return null;
            }

            var match = DeclarationEncodingPattern.Match(prefix);

            return match.Success ? match.Groups["enc"].Value.Trim() : null;
        }

        private static Encoding Lenient(Encoding encoding) => encoding.CodePage switch
        {
            1200 => Encoding.Unicode,
            1201 => Encoding.BigEndianUnicode,
            12000 => Encoding.UTF32,
            12001 => new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: false),
            _ => Encoding.UTF8
        };

        private static Encoding? ResolveEncoding(string name, Encoding candidate)
        {
            var normalized = name.Trim().ToLowerInvariant();

            try
            {
                var builtIn = normalized switch
                {
                    "utf-8" or "utf8" => new UTF8Encoding(false, throwOnInvalidBytes: true),
                    "utf-16" or "utf16" or "unicode" => candidate.CodePage switch
                    {
                        1201 => new UnicodeEncoding(true, false, true),
                        _ => new UnicodeEncoding(false, false, true)
                    },
                    "utf-16le" => new UnicodeEncoding(false, false, true),
                    "utf-16be" => new UnicodeEncoding(true, false, true),
                    "utf-32" or "utf32" or "ucs-4" => candidate.CodePage switch
                    {
                        12001 => new UTF32Encoding(true, false, true),
                        _ => new UTF32Encoding(false, false, true)
                    },
                    "utf-32le" => new UTF32Encoding(false, false, true),
                    "utf-32be" => new UTF32Encoding(true, false, true),
                    "us-ascii" or "ascii" => WithExceptionFallback(Encoding.ASCII),
                    "iso-8859-1" or "iso_8859-1" or "iso8859-1" or "latin1" or "latin-1" =>
                        WithExceptionFallback(Encoding.Latin1),
                    _ => null
                };

                if (builtIn is not null)
                {
                    return builtIn;
                }

                // Legacy single-byte code pages (windows-1251, windows-1252 and the rest of the
                // provider's set) are resolved directly rather than by registering the provider
                // globally. The strict clone makes an undefined byte fail the whole source.
                var codePage = CodePagesEncodingProvider.Instance.GetEncoding(normalized);

                return codePage is null ? null : WithExceptionFallback(codePage);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        private static Encoding WithExceptionFallback(Encoding source)
        {
            var clone = (Encoding)source.Clone();
            clone.EncoderFallback = EncoderFallback.ExceptionFallback;
            clone.DecoderFallback = DecoderFallback.ExceptionFallback;

            return clone;
        }
    }
}
