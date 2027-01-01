using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Outcomes;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// In-memory portal session store for unit tests. Configurable results plus a record of
    /// rotations and actions so the Portal resolver and service can be exercised without Redis.
    /// </summary>
    internal sealed class FakePortalSessionStore : IPortalSessionStore
    {
        public Guid? SubscriptionId { get; set; } =
            Guid.Parse("11111111-1111-1111-1111-111111111111");

        public PortalSessionInspection Inspection { get; set; } =
            new(PortalSessionState.Missing, null);

        public PortalSessionResult UseResult { get; set; } =
            new(PortalSessionState.InvalidHash, null);

        public PortalSessionResult ActivateResult { get; set; } =
            new(PortalSessionState.InvalidHash, null);

        public bool Unavailable { get; set; }

        public bool RefreshResult { get; set; } = true;

        public PortalSessionState LastState
        {
            get
            {
                if (Unavailable)
                {
                    return PortalSessionState.Unavailable;
                }

                return UseResult.State;
            }
        }

        public List<(string Mac, string TokenHash, Guid SubscriptionId)> Rotations { get; } = [];

        public List<(string Mac, string TokenHash, string Action)> Uses { get; } = [];

        public List<(string Mac, string TokenHash, TimeSpan Ttl)> Refreshes { get; } = [];

        public List<(string Mac, string TokenHash)> Deletes { get; } = [];

        public List<(string Mac, string TokenHash, string? DeviceHash)> Activations { get; } = [];

        public Task RotateAsync(
            string mac,
            string tokenHash,
            Guid subscriptionId,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            Rotations.Add((mac, tokenHash, subscriptionId));
            SubscriptionId = subscriptionId;

            return Task.CompletedTask;
        }

        public Task<PortalSessionInspection> InspectAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default)
        {
            if (Unavailable)
            {
                return Task.FromResult(
                    new PortalSessionInspection(PortalSessionState.Unavailable, null));
            }

            var inspection = Inspection;

            if (inspection.State is PortalSessionState.PendingForProfile
                && !string.Equals(action, "get_profile", StringComparison.Ordinal))
            {
                inspection = inspection with { State = PortalSessionState.PendingWrongAction };
            }

            return Task.FromResult(Bound(inspection));
        }

        public Task<PortalSessionResult> UseAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default)
        {
            Uses.Add((mac, tokenHash, action));

            return Task.FromResult(
                Unavailable
                    ? new PortalSessionResult(PortalSessionState.Unavailable, null)
                    : Bound(UseResult));
        }

        public Task<PortalSessionResult> ActivateProfileAsync(
            string mac,
            string tokenHash,
            string? deviceHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            Activations.Add((mac, tokenHash, deviceHash));

            return Task.FromResult(
                Unavailable
                    ? new PortalSessionResult(PortalSessionState.Unavailable, null)
                    : Bound(ActivateResult));
        }

        public Task DeleteIfCurrentAsync(
            string mac,
            string tokenHash,
            CancellationToken cancellationToken = default)
        {
            Deletes.Add((mac, tokenHash));

            return Task.CompletedTask;
        }

        public Task<bool> RefreshAsync(
            string mac,
            string tokenHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            Refreshes.Add((mac, tokenHash, ttl));

            return Task.FromResult(!Unavailable && RefreshResult);
        }

        private PortalSessionInspection Bound(PortalSessionInspection inspection)
            => inspection.SubscriptionId is null
                && inspection.State is PortalSessionState.PendingForProfile
                    or PortalSessionState.Profiled
                    or PortalSessionState.PendingWrongAction
                ? inspection with { SubscriptionId = SubscriptionId }
                : inspection;

        private PortalSessionResult Bound(PortalSessionResult result)
            => result.SubscriptionId is null
                && result.State is PortalSessionState.PendingForProfile
                    or PortalSessionState.Profiled
                    or PortalSessionState.Activated
                ? result with { SubscriptionId = SubscriptionId }
                : result;
    }
}
