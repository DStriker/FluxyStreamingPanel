namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// The container format of one downloaded guide payload, decided by its leading magic bytes.
    /// </summary>
    public enum EpgSourcePayloadFormat
    {
        /// <summary>Anything that is not a gzip stream or a zip archive - treated as XML text.</summary>
        PlainXml,

        /// <summary>A gzip stream starting with <c>1F 8B</c>.</summary>
        GZip,

        /// <summary>
        /// A zip archive starting with <c>PK</c> followed by one of the entry or directory
        /// signatures <c>03 04</c>, <c>05 06</c> or <c>07 08</c>.
        /// </summary>
        Zip
    }
}
