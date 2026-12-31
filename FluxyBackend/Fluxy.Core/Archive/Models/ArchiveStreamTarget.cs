namespace Fluxy.Core.Archive.Models
{
    /// <summary>
    /// A visible permanent stream that may serve its archive through timeshift.
    /// </summary>
    /// <remarks>
    /// Returned only when the stream is Running, Permanent, has archive enabled and belongs to
    /// one of the subscription's effective bouquets. A null answer is never distinguished from
    /// an invisible or inactive target on the wire.
    /// </remarks>
    public sealed record ArchiveStreamTarget
    {
        /// <summary>Identifier of the stream.</summary>
        public required Guid Id { get; init; }

        /// <summary>Current supervised stream process identifier when known, or null.</summary>
        public int? ProcessPid { get; init; }
    }
}
