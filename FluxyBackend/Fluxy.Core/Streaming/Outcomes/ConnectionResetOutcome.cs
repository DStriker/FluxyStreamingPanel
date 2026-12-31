namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The result of resetting all active connections of one subscription.
    /// </summary>
    public sealed record ConnectionResetOutcome
    {
        /// <summary>Whether the subscription existed and was in the caller's reach.</summary>
        public required bool Found { get; init; }

        /// <summary>Number of live connection rows stamped ended by this reset.</summary>
        public int ResetCount { get; init; }

        /// <summary>The subscription was missing or outside the caller's reach.</summary>
        public static ConnectionResetOutcome NotFound() => new() { Found = false };

        /// <summary>The reset ran and stamped <paramref name="count"/> live rows.</summary>
        public static ConnectionResetOutcome Reset(int count)
            => new() { Found = true, ResetCount = count };
    }
}
