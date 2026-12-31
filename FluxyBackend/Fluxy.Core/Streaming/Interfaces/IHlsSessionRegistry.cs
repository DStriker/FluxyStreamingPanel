namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// The process-wide registry of HLS sessions, keyed by the connection row that opened them.
    /// </summary>
    /// <remarks>
    /// One HLS playlist entry opens one connection row and registers one session. Playlist
    /// reloads and segment fetches validate and touch that session without consuming a second
    /// slot. Sessions carry the cancellation token of the active relay registry so reset-all and
    /// stop/process-exit cancellation are observed immediately.
    /// </remarks>
    public interface IHlsSessionRegistry
    {
        /// <summary>Registers one HLS session for a live connection.</summary>
        /// <param name="connectionId">Connection row identifier.</param>
        /// <param name="subscriptionId">Subscription that opened the session.</param>
        /// <param name="streamId">Generated video stream identifier.</param>
        /// <param name="accessQuery">Sanitized access query fragment to preserve on segment URLs, or null.</param>
        /// <param name="registryToken">Cancellation token of the active relay registry entry.</param>
        void Register(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            string? accessQuery,
            CancellationToken registryToken);

        /// <summary>
        /// Validates that a session belongs to the subscription and stream and is uncancelled,
        /// then records activity.
        /// </summary>
        /// <param name="connectionId">Connection row identifier from the session query.</param>
        /// <param name="subscriptionId">Subscription resolved by the guard.</param>
        /// <param name="streamId">Stream identifier from the route.</param>
        /// <param name="accessQuery">Sanitized access query stored at registration.</param>
        /// <returns>True when the session is valid and was touched.</returns>
        bool TryValidateAndTouch(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            out string? accessQuery);

        /// <summary>Removes one session. Idempotent.</summary>
        /// <param name="connectionId">Connection row identifier.</param>
        void Remove(Guid connectionId);

        /// <summary>
        /// Removes every session belonging to one stream and returns their connection ids so the
        /// caller can unregister the corresponding active-relay entries.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <returns>Connection identifiers of the removed sessions.</returns>
        IReadOnlyList<Guid> RemoveForStream(Guid streamId);

        /// <summary>Removes every session belonging to one subscription.</summary>
        /// <param name="subscriptionId">Subscription identifier.</param>
        /// <returns>Number of sessions removed.</returns>
        int RemoveForSubscription(Guid subscriptionId);

        /// <summary>
        /// Removes and returns sessions that are idle past <paramref name="idle"/> or whose
        /// registry token has been cancelled.
        /// </summary>
        /// <param name="now">Current instant.</param>
        /// <param name="idle">Idle timeout.</param>
        IReadOnlyList<Guid> TakeExpired(DateTimeOffset now, TimeSpan idle);
    }
}
