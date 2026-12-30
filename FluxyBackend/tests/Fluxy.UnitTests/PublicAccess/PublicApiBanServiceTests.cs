using Fluxy.Application.Blacklists.Utils;
using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Models;
using Fluxy.Core.Blacklists.ReadModels;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.PublicAccess.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// Automatic ban lifecycle: fresh insert, preserved active manual/automatic entries, expired
    /// automatic refresh, unique-violation retry, invalid address refusal and firewall sync.
    /// </summary>
    public sealed class PublicApiBanServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task CreatesATwentyFourHourAutomaticBanAndReconcilesTheFirewall()
        {
            var entries = new FakeEntries();
            var unit = new FakeUnitOfWork();
            var firewall = new FakeFirewall();
            var service = Build(entries, unit, firewall);

            await service.EnsureBanAsync("2001:0db8::1", TestContext.Current.CancellationToken);

            var added = Assert.Single(entries.Added);
            Assert.Equal(BlacklistType.Ip, added.Type);
            Assert.Equal("2001:db8::1", added.Write!.Value);
            Assert.True(added.Write.IsAuto);
            Assert.Equal(Now.AddHours(24), added.Write.ExpiresAt);
            Assert.Equal(1, unit.Saves);
            Assert.Equal(1, firewall.Reconciles);
        }

        [Fact]
        public async Task AnActiveManualEntryIsPreservedAndNoDuplicateIsCreated()
        {
            var entries = new FakeEntries
            {
                IpEntries =
                [
                    Entry("203.0.113.5", isAuto: false, expiresAt: null)
                ]
            };
            var unit = new FakeUnitOfWork();
            var firewall = new FakeFirewall();
            var service = Build(entries, unit, firewall);

            await service.EnsureBanAsync("203.0.113.5", TestContext.Current.CancellationToken);

            Assert.Empty(entries.Added);
            Assert.Equal(0, unit.Saves);
        }

        [Fact]
        public async Task AnExpiredAutomaticEntryIsRefreshedByTwentyFourHours()
        {
            var expired = Entry("203.0.113.5", isAuto: true, expiresAt: Now.AddMinutes(-1));
            var entries = new FakeEntries { IpEntries = [expired] };
            var unit = new FakeUnitOfWork();
            var firewall = new FakeFirewall();
            var service = Build(entries, unit, firewall);

            await service.EnsureBanAsync("203.0.113.5", TestContext.Current.CancellationToken);

            Assert.Empty(entries.Added);
            Assert.Equal((expired.Id, Now.AddHours(24)), Assert.Single(entries.Refreshed));
            Assert.Equal(1, unit.Saves);
            Assert.Equal(1, firewall.Reconciles);
        }

        [Fact]
        public async Task AnActiveAutomaticEntryIsLeftAlone()
        {
            var entries = new FakeEntries
            {
                IpEntries = [Entry("203.0.113.5", isAuto: true, expiresAt: Now.AddHours(2))]
            };
            var service = Build(entries, new FakeUnitOfWork(), new FakeFirewall());

            await service.EnsureBanAsync("203.0.113.5", TestContext.Current.CancellationToken);

            Assert.Empty(entries.Added);
            Assert.Empty(entries.Refreshed);
        }

        [Fact]
        public async Task UniqueViolationRetriesTheRefreshByValue()
        {
            var entries = new FakeEntries();
            var unit = new FakeUnitOfWork(
                new UniqueViolationException(BlacklistEntryRules.TypeValueIndexName, null));
            var firewall = new FakeFirewall();
            var service = Build(entries, unit, firewall);

            await service.EnsureBanAsync("203.0.113.5", TestContext.Current.CancellationToken);

            Assert.Equal("203.0.113.5", entries.RefreshByValueValue);
            Assert.Equal(Now.AddHours(24), entries.RefreshByValueExpiry);
            Assert.Equal(1, firewall.Reconciles);
        }

        [Fact]
        public async Task AnInvalidAddressDoesNotCreateABan()
        {
            var entries = new FakeEntries();
            var firewall = new FakeFirewall();
            var service = Build(entries, new FakeUnitOfWork(), firewall);

            await service.EnsureBanAsync("not-an-address", TestContext.Current.CancellationToken);

            Assert.Empty(entries.Added);
            Assert.Equal(0, firewall.Reconciles);
        }

        private static PublicApiBanService Build(
            FakeEntries entries,
            FakeUnitOfWork unit,
            FakeFirewall firewall)
            => new(
                entries,
                unit,
                firewall,
                new FakeTimeProvider(Now),
                NullLogger<PublicApiBanService>.Instance);

        private static BlacklistEntry Entry(string value, bool isAuto, DateTimeOffset? expiresAt)
            => new()
            {
                Id = Guid.NewGuid(),
                Type = BlacklistType.Ip,
                Value = value,
                BlockedAttempts = 0,
                IsAuto = isAuto,
                ExpiresAt = expiresAt,
                CreatedAt = Now,
                UpdatedAt = Now
            };

        private sealed class FakeEntries : IBlacklistEntryRepository
        {
            public IReadOnlyList<BlacklistEntry> IpEntries { get; init; } = [];

            public List<(BlacklistType Type, BlacklistEntryWrite Write)> Added { get; } = [];

            public List<(Guid Id, DateTimeOffset Expiry)> Refreshed { get; } = [];

            public string? RefreshByValueValue { get; private set; }

            public DateTimeOffset? RefreshByValueExpiry { get; private set; }

            public Task<BlacklistEntryPage> GetPageAsync(
                BlacklistType type,
                int page,
                int pageSize,
                string? search,
                BlacklistSortField sortBy,
                BlacklistSortOrder sortOrder,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<BlacklistEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveIpEntriesAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> ListIpEntriesAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(IpEntries);

            public Task<IReadOnlyList<BlacklistEntry>> ListExpiredAutoAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> RemoveExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<BlacklistEntry?> FindByTypeValueAsync(BlacklistType type, string value, CancellationToken cancellationToken = default)
                => Task.FromResult<BlacklistEntry?>(null);

            public Task<bool> IsValueTakenAsync(BlacklistType type, string value, Guid? exceptEntry, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<Guid> AddAsync(BlacklistType type, BlacklistEntryWrite entry, CancellationToken cancellationToken = default)
            {
                Added.Add((type, entry));
                return Task.FromResult(Guid.NewGuid());
            }

            public Task<bool> UpdateAsync(Guid id, BlacklistEntryWrite entry, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> RemoveAllAsync(BlacklistType type, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task IncrementBlockedAttemptsAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> RefreshExpiryAsync(Guid id, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
            {
                Refreshed.Add((id, expiresAt));
                return Task.FromResult(true);
            }

            public Task<int> RefreshAutoExpiryByValueAsync(string value, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
            {
                RefreshByValueValue = value;
                RefreshByValueExpiry = expiresAt;
                return Task.FromResult(1);
            }
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            private readonly Exception? _failure;

            public FakeUnitOfWork(Exception? failure = null) => _failure = failure;

            public int Saves { get; private set; }

            public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                Saves += 1;
                return _failure is null ? Task.CompletedTask : Task.FromException(_failure);
            }

            public Task<T> ExecuteInTransactionAsync<T>(
                Func<CancellationToken, Task<T>> work,
                CancellationToken cancellationToken = default)
                => work(cancellationToken);
        }

        private sealed class FakeFirewall : IPublicApiFirewallService
        {
            public int Reconciles { get; private set; }

            public Task ReconcileAsync(CancellationToken cancellationToken = default)
            {
                Reconciles += 1;
                return Task.CompletedTask;
            }
        }
    }
}
