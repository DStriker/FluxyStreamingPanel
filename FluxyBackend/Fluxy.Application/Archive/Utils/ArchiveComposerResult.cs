namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// The outcome of one composer run: whether the run failed and must be retried.
    /// </summary>
    public sealed record ArchiveComposerResult
    {
        /// <summary>True when an invalid sequence or an I/O failure ended the run early.</summary>
        public required bool Failed { get; init; }

        /// <summary>A clean composer run.</summary>
        public static ArchiveComposerResult Success() => new() { Failed = false };

        /// <summary>A failed composer run.</summary>
        public static ArchiveComposerResult Failure() => new() { Failed = true };
    }
}
