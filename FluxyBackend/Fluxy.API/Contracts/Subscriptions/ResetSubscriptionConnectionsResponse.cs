namespace Fluxy.API.Contracts.Subscriptions
{
    /// <summary>
    /// The answer to a reset-all-connections request: how many live connection rows were stamped
    /// ended by the reset.
    /// </summary>
    public sealed record ResetSubscriptionConnectionsResponse
    {
        /// <summary>Stable outcome code: <c>connections_reset</c>.</summary>
        public required string Code { get; init; }

        /// <summary>English fallback sentence naming the reset count.</summary>
        public required string Message { get; init; }

        /// <summary>Number of live connection rows the reset ended.</summary>
        public required int ResetCount { get; init; }
    }
}
