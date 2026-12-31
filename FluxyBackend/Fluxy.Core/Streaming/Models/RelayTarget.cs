using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// A visible content target and the source list the relay may use for it.
    /// </summary>
    /// <remarks>
    /// The repository returns a target only when it is active and present in at least one of the
    /// subscription's effective bouquets. The service decides the stream-type and P3a/P3b gates
    /// after that visibility answer, so an invisible target never reaches them.
    /// </remarks>
    public sealed record RelayTarget
    {
        /// <summary>Which content family the target belongs to.</summary>
        public required RelayTargetKind Kind { get; init; }

        /// <summary>Identifier of the target row.</summary>
        public required Guid Id { get; init; }

        /// <summary>How the installation serves the target.</summary>
        public required RelayDeliveryMode Mode { get; init; }

        /// <summary>
        /// Configured sources in stored order. Video/audio streams carry their failover list; VOD
        /// items and episodes carry one source.
        /// </summary>
        public required IReadOnlyList<string> Sources { get; init; }

        /// <summary>Stored active source reported by the relay, or null when none is recorded.</summary>
        public string? ActiveSource { get; init; }

        /// <summary>Persisted generated process identifier when known, or null.</summary>
        public int? ProcessPid { get; init; }
    }
}
