using Fluxy.Core.Streams.Enums;

namespace Fluxy.Core.Streams.Rows
{
    /// <summary>
    /// The lifecycle columns startup reconciliation reads for the generated-family rows and any
    /// row that still carries a persisted process identifier.
    /// </summary>
    public sealed record VideoStreamProcessState
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Stream kind.</summary>
        public required VideoStreamType Type { get; init; }

        /// <summary>Desired stored status.</summary>
        public required VideoStreamStatus Status { get; init; }

        /// <summary>Persisted process identifier, or null.</summary>
        public int? ProcessPid { get; init; }

        /// <summary>Stored active source, or null.</summary>
        public string? ActiveSource { get; init; }
    }
}
