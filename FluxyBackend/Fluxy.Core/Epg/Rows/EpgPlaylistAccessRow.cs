namespace Fluxy.Core.Epg.Rows
{
    /// <summary>
    /// The stored facts a playlist must pass before the public guide may be served to it.
    /// </summary>
    /// <remarks>
    /// No status is computed here: the repository answers the three stored facts and the
    /// service composes the state with <c>SubscriptionStatusComposition</c> and the injected
    /// clock, so the "now" used for expiry is the request's clock rather than the database's.
    /// </remarks>
    public sealed record EpgPlaylistAccessRow
    {
        /// <summary>Moment the subscription lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Whether the owner's effective status, or its group's, is Blocked.</summary>
        public required bool OwnerBlocked { get; init; }

        /// <summary>Whether the subscription counts as a trial, plan-attached value first.</summary>
        public required bool EffectiveTrial { get; init; }
    }
}
