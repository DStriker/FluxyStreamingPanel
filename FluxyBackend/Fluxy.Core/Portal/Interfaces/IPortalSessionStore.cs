using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Outcomes;

namespace Fluxy.Core.Portal.Interfaces
{
    /// <summary>
    /// Per-MAC Redis session state machine of the Stalker portal protocol.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A MAC has at most one active session. Every handshake atomically rotates it to a fresh
    /// pending token; the old token becomes invalid immediately and never deletes the newer one.
    /// </para>
    /// <para>
    /// Only the SHA-256 hex digest of a token is ever stored. State-changing operations compare the
    /// presented digest in C# constant time and then re-check it atomically inside a Lua script so
    /// a concurrent rotation cannot be acted on by a stale token.
    /// </para>
    /// </remarks>
    public interface IPortalSessionStore
    {
        /// <summary>
        /// Replaces the MAC's session with a fresh pending token hash bound to one subscription and
        /// the given TTL. Best effort: an unavailable Redis logs and stores nothing rather than
        /// failing the handshake.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the minted token.</param>
        /// <param name="subscriptionId">Subscription the session is bound to.</param>
        /// <param name="ttl">Sliding session lifetime.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task RotateAsync(
            string mac,
            string tokenHash,
            Guid subscriptionId,
            TimeSpan ttl,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads and classifies a MAC's session without mutating it, used by the guard.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the presented token.</param>
        /// <param name="action">Requested action, lower-case.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalSessionInspection> InspectAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Uses a session for an action: a profiled session returns profiled (without refreshing
        /// its TTL — the caller refreshes only after policy/action validation succeeds); a pending
        /// session presented for <c>get_profile</c> stays pending for activation; a pending
        /// session used for any other action is annulled atomically; a mismatched token never
        /// touches the key.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the presented token.</param>
        /// <param name="action">Requested action, lower-case.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalSessionResult> UseAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Activates a pending session into a profiled one, binding the device hash (or empty),
        /// and refreshes its TTL. A matching already-profiled session is refreshed and returned as
        /// profiled; a mismatched or rotated hash returns invalid.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the presented token.</param>
        /// <param name="deviceHash">Device identity hash to bind, or null/empty.</param>
        /// <param name="ttl">Sliding session lifetime.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalSessionResult> ActivateProfileAsync(
            string mac,
            string tokenHash,
            string? deviceHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes the MAC's key only when its stored hash still matches the presented one and the
        /// stored state is still <c>pending</c>. A concurrent activation into a profiled session
        /// is therefore never annulled by a stale failure path.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the token that must still be current.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task DeleteIfCurrentAsync(
            string mac,
            string tokenHash,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Refreshes a profiled matching session's sliding TTL. Called only after the caller's
        /// policy/action validation succeeded; missing, mismatched, pending or unavailable
        /// sessions return false and their TTL is not touched.
        /// </summary>
        /// <param name="mac">Canonical MAG MAC.</param>
        /// <param name="tokenHash">SHA-256 hex digest of the presented token.</param>
        /// <param name="ttl">Sliding session lifetime.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> RefreshAsync(
            string mac,
            string tokenHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default);
    }
}
