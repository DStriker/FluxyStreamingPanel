namespace Fluxy.Core.Archive.Models
{
    /// <summary>
    /// One committed chunk of an archive media file: its absolute start and end and the byte
    /// range it occupies inside the recording file.
    /// </summary>
    public sealed record ArchiveChunk
    {
        /// <summary>Absolute instant the chunk starts.</summary>
        public required DateTimeOffset Start { get; init; }

        /// <summary>Absolute instant the chunk ends.</summary>
        public required DateTimeOffset End { get; init; }

        /// <summary>Byte offset of the chunk inside the recording file; contiguous from zero.</summary>
        public required long ByteOffset { get; init; }

        /// <summary>Byte length of the chunk as appended.</summary>
        public required long ByteLength { get; init; }
    }
}
