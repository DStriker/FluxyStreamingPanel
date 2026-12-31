namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// One logical byte slice of a timeshift response: a reading range inside one archive file.
    /// </summary>
    public sealed record ArchiveByteSlice
    {
        /// <summary>Absolute server path of the archive media file.</summary>
        public required string FilePath { get; init; }

        /// <summary>Byte offset inside the file where the slice starts.</summary>
        public required long ByteOffset { get; init; }

        /// <summary>Number of bytes the slice contributes to the logical stream.</summary>
        public required long ByteLength { get; init; }
    }
}
