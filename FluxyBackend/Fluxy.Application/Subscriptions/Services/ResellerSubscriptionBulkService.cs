using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.Outcomes;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Applies one of the six reseller-settable operations to a set of the caller's own
    /// subscriptions, one row at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The operations themselves are the single-row service's in a loop: a <c>prolong</c> is still
    /// the charge and the expiry rule, a <c>change-server</c> is still the preferred-server write
    /// that proves the server exists, and the three clears are still the field writes. What is
    /// added here is collective only - the body allowlist, checked before any row is read, and the
    /// per-row report including the per-row charge a prolong carries.
    /// </para>
    /// <para>
    /// <b>A body refusal is whole-request; a row refusal is per-row.</b> An unknown or forbidden
    /// action, no identifiers, or too many are refused before the run and answer one error map;
    /// every identifier the body named is otherwise answered in its own entry, a foreign id as
    /// <see cref="ResellerSubscriptionAction.NotFound"/> rather than a whole-request 404.
    /// </para>
    /// </remarks>
    public sealed class ResellerSubscriptionBulkService : IResellerSubscriptionBulkService
    {
        private readonly IResellerSubscriptionService _subscriptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSubscriptionBulkService"/> class.
        /// </summary>
        /// <param name="subscriptions">Service holding the single-row operations.</param>
        public ResellerSubscriptionBulkService(IResellerSubscriptionService subscriptions)
        {
            _subscriptions = subscriptions;
        }

        /// <inheritdoc />
        public async Task<BulkResellerSubscriptionOutcome> BulkAsync(
            Guid resellerId,
            ResellerBulkSubscriptionOperation operation,
            CancellationToken cancellationToken = default)
        {
            // The body is judged before any row is read: the four admin-only operations are
            // refused by name, and a selection with nothing in it is refused rather than answered
            // with an empty run.
            var ids = operation.SubscriptionIds.Distinct().ToList();

            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody(
                operation.Action,
                ids);

            if (errors.Count > 0 || action is null)
            {
                return new BulkResellerSubscriptionOutcome
                {
                    Action = action,
                    Errors = errors,
                    Items = []
                };
            }

            // A server change without a server is a payload an operation cannot run without: every
            // row is answered with the field that was missing rather than the run reporting
            // success over rows it never changed.
            if (action is ResellerBulkAction.ChangeServer && operation.ServerId is null)
            {
                return new BulkResellerSubscriptionOutcome
                {
                    Action = action,
                    Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        [nameof(ResellerBulkSubscriptionOperation.ServerId)] =
                            ResellerSubscriptionRules.BulkServerRequiredRule
                    },
                    Items = []
                };
            }

            var items = new List<BulkResellerSubscriptionItemResult>(ids.Count);

            foreach (var id in ids)
            {
                items.Add(await RunAsync(resellerId, action.Value, id, operation, cancellationToken));
            }

            return new BulkResellerSubscriptionOutcome { Action = action, Items = items };
        }

        /// <summary>Runs one operation against one subscription and reports how it ended.</summary>
        private async Task<BulkResellerSubscriptionItemResult> RunAsync(
            Guid resellerId,
            ResellerBulkAction action,
            Guid id,
            ResellerBulkSubscriptionOperation operation,
            CancellationToken cancellationToken)
        {
            // Ownership is checked per row by the single-row service: a foreign id answers
            // NotFound in its own entry, and no field of it is written. The transport reports that
            // as a per-row subscription_not_found, never as a whole-request 404.
            var outcome = action switch
            {
                ResellerBulkAction.Prolong =>
                    await _subscriptions.ProlongAsync(resellerId, id, cancellationToken),

                ResellerBulkAction.ChangeServer =>
                    await _subscriptions.UpdateAsync(
                        resellerId,
                        id,
                        new ResellerSubscriptionPatch
                        {
                            PreferredServerId = operation.ServerId
                        },
                        cancellationToken),

                ResellerBulkAction.ClearServer =>
                    await _subscriptions.UpdateAsync(
                        resellerId,
                        id,
                        new ResellerSubscriptionPatch { ClearPreferredServer = true },
                        cancellationToken),

                ResellerBulkAction.DeletePlaylist =>
                    await _subscriptions.UpdateAsync(
                        resellerId,
                        id,
                        new ResellerSubscriptionPatch { PlaylistId = string.Empty },
                        cancellationToken),

                ResellerBulkAction.DeleteMag =>
                    await _subscriptions.UpdateAsync(
                        resellerId,
                        id,
                        new ResellerSubscriptionPatch { MagMac = string.Empty },
                        cancellationToken),

                ResellerBulkAction.DeleteEnigma2 =>
                    await _subscriptions.UpdateAsync(
                        resellerId,
                        id,
                        new ResellerSubscriptionPatch { Enigma2Mac = string.Empty },
                        cancellationToken),

                // Unreachable: the enum holds no other member and the body was validated against
                // it. Thrown rather than skipped, because an entry missing from the answer is a
                // row the client believes it acted on and the server never mentioned.
                _ => throw new ArgumentOutOfRangeException(
                    nameof(action),
                    action,
                    "Unknown reseller bulk action.")
            };

            return new BulkResellerSubscriptionItemResult
            {
                SubscriptionId = id,
                Action = outcome.Action,
                Errors = outcome.Errors,
                CreditsCharged = outcome.Cost ?? 0
            };
        }
    }
}
