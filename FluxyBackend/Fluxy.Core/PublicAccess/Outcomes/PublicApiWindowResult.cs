namespace Fluxy.Core.PublicAccess.Outcomes
{
    /// <summary>
    /// The result of one atomic sliding-window observation against the window store.
    /// </summary>
    /// <remarks>
    /// <see cref="Available"/> is false only when the underlying store could not answer at all;
    /// the throttle service treats that as fail-closed. <see cref="Exceeded"/> signals that the
    /// count passed the configured limit and the window was cleared for a ban.
    /// </remarks>
    public sealed record PublicApiWindowResult
    {
        /// <summary>Whether the window store answered.</summary>
        public required bool Available { get; init; }

        /// <summary>Whether a suspicious-request window was active after this observation.</summary>
        public required bool Active { get; init; }

        /// <summary>Count inside the window after this observation.</summary>
        public required int Count { get; init; }

        /// <summary>Whether the count exceeded the configured limit.</summary>
        public required bool Exceeded { get; init; }

        /// <summary>The answer when the window store is unreachable.</summary>
        public static PublicApiWindowResult Unavailable()
            => new() { Available = false, Active = false, Count = 0, Exceeded = false };
    }
}
