namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// Classifies downloaded guide bytes by their leading magic bytes, so the fetcher's
    /// format-aware wire cap and the archive reader's unpacking decision share one rule.
    /// </summary>
    /// <remarks>
    /// The rules are the contract of both callers: gzip starts <c>1F 8B</c>; zip starts <c>PK</c>
    /// followed by <c>03 04</c>, <c>05 06</c> or <c>07 08</c>; everything else is plain XML.
    /// Response headers and content types never select the format. A prefix shorter than four
    /// bytes is classified on what is present, so a two-byte gzip prefix still identifies as
    /// gzip while a one-byte body is plain.
    /// </remarks>
    public static class EpgSourcePayloadClassifier
    {
        /// <summary>Number of leading bytes needed to classify every recognised format.</summary>
        public const int PrefixLength = 4;

        /// <summary>
        /// Classifies a payload from its leading bytes (at most <see cref="PrefixLength"/> are
        /// read, though a longer span is accepted and ignored past that point).
        /// </summary>
        /// <param name="prefix">The leading bytes of the payload, possibly shorter than the prefix length at EOF.</param>
        /// <returns>The detected container format.</returns>
        public static EpgSourcePayloadFormat Classify(ReadOnlySpan<byte> prefix)
        {
            if (prefix.Length >= 2 && prefix[0] == 0x1F && prefix[1] == 0x8B)
            {
                return EpgSourcePayloadFormat.GZip;
            }

            if (prefix.Length >= 4
                && prefix[0] == 0x50
                && prefix[1] == 0x4B
                && (prefix[2], prefix[3]) is (0x03, 0x04) or (0x05, 0x06) or (0x07, 0x08))
            {
                return EpgSourcePayloadFormat.Zip;
            }

            return EpgSourcePayloadFormat.PlainXml;
        }
    }
}
