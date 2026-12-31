using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Subscriptions.Repositories;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Resets all active connections of one subscription: ownership narrowing, subscription-row
    /// lock, in-process cancellation and idempotent ending of every live row.
    /// </summary>
    public sealed class SubscriptionConnectionResetService : ISubscriptionConnectionResetService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IConnectionLogRepository _logs;
        private readonly IActiveRelayRegistry _registry;
        private readonly IUnitOfWork _unitOfWork;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="SubscriptionConnectionResetService"/> class.
        /// </summary>
        public SubscriptionConnectionResetService(
            ISubscriptionRepository subscriptions,
            IConnectionLogRepository logs,
            IActiveRelayRegistry registry,
            IUnitOfWork unitOfWork,
            TimeProvider time)
        {
            _subscriptions = subscriptions;
            _logs = logs;
            _registry = registry;
            _unitOfWork = unitOfWork;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<ConnectionResetOutcome> ResetAsync(
            Guid subscriptionId,
            Guid? resellerId = null,
            Guid? ownerId = null,
            CancellationToken cancellationToken = default)
        {
            var detail = await _subscriptions.GetAsync(subscriptionId, cancellationToken);

            if (detail is null)
            {
                return ConnectionResetOutcome.NotFound();
            }

            if (resellerId is { } reseller && detail.ResellerId != reseller)
            {
                return ConnectionResetOutcome.NotFound();
            }

            if (ownerId is { } owner && detail.UserId != owner)
            {
                return ConnectionResetOutcome.NotFound();
            }

            var now = _time.GetUtcNow();

            var resetCount = await _unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await _logs.LockSubscriptionForUpdateAsync(subscriptionId, token);

                    // Stamp the live rows first, under the same subscription lock the opens take:
                    // the update's affected-row count is exactly what this reset reports, and a
                    // cancellation-triggered relay cleanup cannot steal a row from that count
                    // because its own predicate (`ended_at IS NULL`) now sees the stamp. Registry
                    // cancellation follows before commit so no byte stream survives the reset.
                    var stamped = await _logs.EndAllLiveForSubscriptionAsync(subscriptionId, now, token);

                    _registry.CancelAllForSubscription(subscriptionId);

                    return stamped;
                },
                cancellationToken);

            return ConnectionResetOutcome.Reset(resetCount);
        }
    }
}
