using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// In-memory subscription repository for the public-access tests. The public-access row and
    /// its pin columns are mutable under a lock so concurrent first requests can exercise the
    /// conditional pin writer; every unrelated member is unsupported.
    /// </summary>
    internal sealed class FakeSubscriptionRepository : ISubscriptionRepository
    {
        private readonly object _gate = new();

        public SubscriptionPublicAccessRow? Row { get; set; }

        public SubscriptionDetail? Detail { get; set; }

        public string? PinnedCountryCode { get; private set; }

        public string? PinnedIsp { get; private set; }

        public string? LookedUpPlaylistId { get; private set; }

        public string? LookedUpMagMac { get; private set; }

        public string? LookedUpPlayToken { get; private set; }

        public int SetPinsCalls { get; private set; }

        public List<(bool Country, bool Isp)> ClearCalls { get; } = [];

        public void Seed(SubscriptionPublicAccessRow row)
        {
            Row = row;
            PinnedCountryCode = row.PinnedCountryCode;
            PinnedIsp = row.PinnedIsp;
        }

        public Task<SubscriptionPublicAccessRow?> GetPublicAccessAsync(
            string? playlistId,
            string? magMac,
            string? playToken,
            CancellationToken cancellationToken = default)
        {
            LookedUpPlaylistId = playlistId;
            LookedUpMagMac = magMac;
            LookedUpPlayToken = playToken;

            lock (_gate)
            {
                if (Row is null)
                {
                    return Task.FromResult<SubscriptionPublicAccessRow?>(null);
                }

                return Task.FromResult<SubscriptionPublicAccessRow?>(Row with
                {
                    PinnedCountryCode = PinnedCountryCode,
                    PinnedIsp = PinnedIsp
                });
            }
        }

        public Task<SubscriptionPins> SetPinsIfUnsetAsync(
            Guid subscriptionId,
            string? countryCode,
            string? isp,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                SetPinsCalls += 1;

                if (countryCode is not null && PinnedCountryCode is null)
                {
                    PinnedCountryCode = countryCode;
                }

                if (isp is not null && PinnedIsp is null)
                {
                    PinnedIsp = isp;
                }

                return Task.FromResult(new SubscriptionPins
                {
                    CountryCode = PinnedCountryCode,
                    Isp = PinnedIsp
                });
            }
        }

        public Task ClearPinsAsync(
            Guid subscriptionId,
            bool clearCountry,
            bool clearIsp,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                ClearCalls.Add((clearCountry, clearIsp));

                if (clearCountry)
                {
                    PinnedCountryCode = null;
                }

                if (clearIsp)
                {
                    PinnedIsp = null;
                }
            }

            return Task.CompletedTask;
        }

        public Task<SubscriptionPage> GetPageAsync(
            int page,
            int pageSize,
            string? search,
            Guid? ownerId,
            Guid? creatorId,
            SubscriptionStatus? status,
            SubscriptionSortField sortBy,
            SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<SubscriptionDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Detail is not null && Detail.Id == id ? Detail : null);

        public Task<Subscription?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> IsPlaylistIdTakenAsync(string playlistId, Guid? exceptSubscription, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> PlaylistIdExistsAsync(string playlistId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> IsMagMacTakenAsync(string mac, Guid? exceptSubscription, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> IsEnigma2MacTakenAsync(string mac, Guid? exceptSubscription, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<SubscriptionOwnerContext?> GetOwnerContextAsync(Guid userId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<SubscriptionPlanContext?> GetPlanContextAsync(Guid planId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> GetAllBouquetIdsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> GetExistingBouquetIdsAsync(IReadOnlyCollection<Guid> bouquetIds, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Guid> AddAsync(NewSubscription subscription, IReadOnlyList<Guid> bouquetIds, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateAsync(Guid id, Subscription subscription, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> SetPlayTokenAsync(
            Guid subscriptionId,
            string token,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ReplaceBouquetsAsync(Guid subscriptionId, IReadOnlyList<Guid> bouquetIds, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> CountForPlanAsync(Guid planId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PreferredServerUserCountRow>> ReadPreferredServerUserCountsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SubscriptionOwnerRow>> ReadOwnersAsync(Guid resellerId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
