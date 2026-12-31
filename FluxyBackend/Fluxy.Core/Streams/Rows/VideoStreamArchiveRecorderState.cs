using Fluxy.Core.Streams.Enums;

namespace Fluxy.Core.Streams.Rows
{
    /// <summary>
    /// The internal archive-recorder columns startup recovery reads: every stream that still
    /// carries a persisted archive recorder PID.
    /// </summary>
    public sealed record VideoStreamArchiveRecorderState
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Stream kind.</summary>
        public required VideoStreamType Type { get; init; }

        /// <summary>Persisted archive recorder process identifier.</summary>
        public required int ArchiveRecorderPid { get; init; }
    }
}
