using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Models;
using Fluxy.Core.Blacklists.ReadModels;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.Security.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// Firewall reconciliation: diffs desired active IP rows against managed host rules, adds
    /// missing, removes stale, survives individual firewall failures, and never throws out of a
    /// sweep so the database ban remains effective.
    /// </summary>
    public sealed class PublicApiFirewallServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task AddsMissingAndRemovesStaleManagedRules()
        {
            var entries = new FakeEntries
            {
                ActiveIp = ["203.0.113.5", "2001:0db8::1"]
            };
            var blocker = new FakeBlocker
            {
                Managed = ["198.51.100.7", "203.0.113.5"]
            };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);

            Assert.Equal(["2001:db8::1"], blocker.Added);
            Assert.Equal(["198.51.100.7"], blocker.Removed);
            Assert.Equal(1, entries.RemoveExpiredCalls);
            Assert.Equal(1, blocker.EnsureCalls);
        }

        [Fact]
        public async Task AnEnsureFailureSkipsListingAndDoesNotThrow()
        {
            var entries = new FakeEntries { ActiveIp = ["203.0.113.5"] };
            var blocker = new FakeBlocker { FailEnsure = true, Managed = ["198.51.100.7"] };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);

            Assert.Equal(1, blocker.EnsureCalls);
            Assert.Equal(0, blocker.ListCalls);
            Assert.Empty(blocker.Added);
            Assert.Empty(blocker.Removed);
        }

        [Fact]
        public async Task AnAddFailureDoesNotStopOtherAddsOrRemoves()
        {
            var entries = new FakeEntries
            {
                ActiveIp = ["203.0.113.5", "203.0.113.6"]
            };
            var blocker = new FakeBlocker
            {
                Managed = ["198.51.100.7"],
                FailAddFor = "203.0.113.5"
            };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);

            Assert.Contains("203.0.113.6", blocker.Added);
            Assert.Equal(["198.51.100.7"], blocker.Removed);
        }

        [Fact]
        public async Task AManagedListFailureSkipsAddsAndRemovesAndDoesNotThrow()
        {
            var entries = new FakeEntries { ActiveIp = ["203.0.113.5"] };
            var blocker = new FakeBlocker { FailList = true };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);

            Assert.Empty(blocker.Added);
            Assert.Empty(blocker.Removed);
        }

        [Fact]
        public async Task AnActiveListFailureDoesNotTouchTheFirewallAndDoesNotThrow()
        {
            var entries = new FakeEntries { FailActive = true };
            var blocker = new FakeBlocker { Managed = ["198.51.100.7"] };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);

            Assert.Empty(blocker.Added);
            Assert.Empty(blocker.Removed);
            Assert.Equal(0, blocker.ListCalls);
        }

        [Fact]
        public async Task AManagedRemoveFailureDoesNotThrow()
        {
            var entries = new FakeEntries();
            var blocker = new FakeBlocker
            {
                Managed = ["198.51.100.7"],
                FailRemoveFor = "198.51.100.7"
            };
            var service = Build(entries, blocker);

            await service.ReconcileAsync(TestContext.Current.CancellationToken);
        }

        private static PublicApiFirewallService Build(FakeEntries entries, FakeBlocker blocker)
            => new(
                entries,
                blocker,
                new FakeTimeProvider(Now),
                NullLogger<PublicApiFirewallService>.Instance);

        private static BlacklistEntry Entry(string value)
            => new()
            {
                Id = Guid.NewGuid(),
                Type = BlacklistType.Ip,
                Value = value,
                BlockedAttempts = 0,
                IsAuto = false,
                CreatedAt = Now,
                UpdatedAt = Now
            };

        private sealed class FakeEntries : IBlacklistEntryRepository
        {
            public IReadOnlyList<string> ActiveIp { get; init; } = [];

            public bool FailActive { get; init; }

            public int RemoveExpiredCalls { get; private set; }

            public Task<BlacklistEntryPage> GetPageAsync(BlacklistType type, int page, int pageSize, string? search, BlacklistSortField sortBy, BlacklistSortOrder sortOrder, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<BlacklistEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveIpEntriesAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => FailActive
                    ? Task.FromException<IReadOnlyList<BlacklistEntry>>(new InvalidOperationException("database down"))
                    : Task.FromResult<IReadOnlyList<BlacklistEntry>>(ActiveIp.Select(Entry).ToList());

            public Task<IReadOnlyList<BlacklistEntry>> ListIpEntriesAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> ListExpiredAutoAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> RemoveExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
            {
                RemoveExpiredCalls += 1;
                return Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);
            }

            public Task<BlacklistEntry?> FindByTypeValueAsync(BlacklistType type, string value, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> IsValueTakenAsync(BlacklistType type, string value, Guid? exceptEntry, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<Guid> AddAsync(BlacklistType type, BlacklistEntryWrite entry, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> UpdateAsync(Guid id, BlacklistEntryWrite entry, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> RemoveAllAsync(BlacklistType type, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task IncrementBlockedAttemptsAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> RefreshExpiryAsync(Guid id, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> RefreshAutoExpiryByValueAsync(string value, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeBlocker : IFirewallBlocker
        {
            public IReadOnlyList<string> Managed { get; init; } = [];

            public bool FailList { get; init; }

            public bool FailEnsure { get; init; }

            public string? FailAddFor { get; init; }

            public string? FailRemoveFor { get; init; }

            public int EnsureCalls { get; private set; }

            public int ListCalls { get; private set; }

            public List<string> Added { get; } = [];

            public List<string> Removed { get; } = [];

            public Task EnsureManagedScopeAsync(CancellationToken cancellationToken = default)
            {
                EnsureCalls += 1;

                return FailEnsure
                    ? Task.FromException(new InvalidOperationException("firewall scope ensure failed"))
                    : Task.CompletedTask;
            }

            public Task AddAsync(string address, CancellationToken cancellationToken = default)
            {
                if (address == FailAddFor)
                {
                    throw new InvalidOperationException("firewall add failed");
                }

                Added.Add(address);
                return Task.CompletedTask;
            }

            public Task RemoveAsync(string address, CancellationToken cancellationToken = default)
            {
                if (address == FailRemoveFor)
                {
                    throw new InvalidOperationException("firewall remove failed");
                }

                Removed.Add(address);
                return Task.CompletedTask;
            }

            public Task<IReadOnlyList<string>> ListManagedAsync(CancellationToken cancellationToken = default)
            {
                ListCalls += 1;

                return FailList
                    ? Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("firewall list failed"))
                    : Task.FromResult(Managed);
            }
        }
    }
}
