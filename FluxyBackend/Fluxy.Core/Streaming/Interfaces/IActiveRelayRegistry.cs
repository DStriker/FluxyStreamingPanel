using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// The process-wide registry of live in-process relay sessions, keyed by connection row id.
    /// </summary>
    /// <remarks>
    /// Single-node by design: no persistence and no cross-process coordination. Reset-all cancels
    /// every token registered for one subscription; relay sessions observe cancellation and end
    /// through the idempotent cleanup path. Every entry carries its connection stream kind so a
    /// stream lifecycle can cancel only live generated viewers while preserving timeshift
    /// viewers of completed archive files.
    /// </remarks>
    public interface IActiveRelayRegistry
    {
        /// <summary>Registers one live relay connection and returns its cancellation token.</summary>
        /// <param name="connectionId">Connection row identifier.</param>
        /// <param name="subscriptionId">Subscription the connection belongs to.</param>
        /// <param name="streamId">Stream, VOD item or episode the connection delivers.</param>
        /// <param name="streamKind">Medium kind the connection row carries.</param>
        /// <param name="cancellationToken">Token cancelled when reset cancels this connection.</param>
        /// <returns>True when the connection was registered.</returns>
        bool TryRegister(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            ConnectionStreamKind streamKind,
            out CancellationToken cancellationToken);

        /// <summary>Removes a connection registration. Idempotent.</summary>
        /// <param name="connectionId">Connection row identifier.</param>
        void Unregister(Guid connectionId);

        /// <summary>Cancels every live registration for one subscription.</summary>
        /// <param name="subscriptionId">Subscription whose relays are cancelled.</param>
        /// <returns>Number of registrations cancelled.</returns>
        int CancelAllForSubscription(Guid subscriptionId);

        /// <summary>Cancels every live registration for one stream across subscriptions and kinds.</summary>
        /// <param name="streamId">Stream whose connections are cancelled.</param>
        /// <returns>Number of registrations cancelled.</returns>
        int CancelForStream(Guid streamId);

        /// <summary>
        /// Cancels every live registration for one stream of one connection kind, leaving other
        /// kinds (for example completed-archive timeshift viewers) untouched.
        /// </summary>
        /// <param name="streamId">Stream whose connections are cancelled.</param>
        /// <param name="streamKind">Medium kind to cancel.</param>
        /// <returns>Number of registrations cancelled.</returns>
        int CancelForStream(Guid streamId, ConnectionStreamKind streamKind);

        /// <summary>
        /// Returns a token that cancels when the connection is cancelled by reset or when the
        /// request aborts. Falls back to <paramref name="requestAborted"/> when unregistered.
        /// </summary>
        /// <param name="connectionId">Connection row identifier.</param>
        /// <param name="requestAborted">Token cancelled when the client disconnects.</param>
        CancellationToken LinkedToken(Guid connectionId, CancellationToken requestAborted);
    }
}
