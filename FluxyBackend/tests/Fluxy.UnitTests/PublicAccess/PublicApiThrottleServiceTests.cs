using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// Throttle service policy: zero disables, IP/CIDR whitelist bypasses, store failure fails
    /// closed without a ban, and exceeding the limit ensures the ban then refuses.
    /// </summary>
    public sealed class PublicApiThrottleServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task ZeroLimitDisablesThrottlingWithoutTouchingTheStore()
        {
            var store = new FakeWindowStore();
            var service = Build(store, limit: 0);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: true, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.Allowed, action);
            Assert.Equal(0, store.Calls);
        }

        [Theory]
        [InlineData("203.0.113.5", "203.0.113.0/24")]
        [InlineData("2001:db8::1", "2001:db8::/32")]
        public async Task WhitelistEntryBypassesTheWindow(string ip, string entry)
        {
            var store = new FakeWindowStore();
            var service = Build(store, limit: 20, whitelist: [entry]);

            var action = await service.ObserveAsync(
                ip, openWindow: true, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.Allowed, action);
            Assert.Equal(0, store.Calls);
        }

        [Fact]
        public async Task NonWhitelistedAddressUsesTheConfiguredLimitAndOpenWindowFlag()
        {
            var store = new FakeWindowStore
            {
                Result = new PublicApiWindowResult { Available = true, Active = false, Count = 1, Exceeded = false }
            };
            var service = Build(store, limit: 20, whitelist: ["198.51.100.1"]);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: true, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.Allowed, action);
            Assert.Equal(1, store.Calls);
            Assert.Equal(20, store.LastLimit);
            Assert.True(store.LastOpenWindow);
            Assert.Equal(Now, store.LastNow);
        }

        [Fact]
        public async Task ExceedingTheLimitEnsuresTheBanAndReturnsRateLimited()
        {
            var store = new FakeWindowStore
            {
                Result = new PublicApiWindowResult { Available = true, Active = true, Count = 21, Exceeded = true }
            };
            var bans = new FakeBans();
            var service = Build(store, limit: 20, bans: bans);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: false, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.RateLimited, action);
            Assert.Equal(["203.0.113.5"], bans.Ensured);
        }

        [Fact]
        public async Task AStoreFailureFailsClosedForAnInvalidRequest()
        {
            var store = new FakeWindowStore { Result = PublicApiWindowResult.Unavailable() };
            var bans = new FakeBans();
            var service = Build(store, limit: 20, bans: bans);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: true, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.StoreUnavailable, action);
            Assert.Empty(bans.Ensured);
        }

        [Fact]
        public async Task AStoreFailureFailsOpenForARequestThatPerformsNoThrottleWrite()
        {
            var store = new FakeWindowStore { Result = PublicApiWindowResult.Unavailable() };
            var service = Build(store, limit: 20);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: false, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.Allowed, action);
        }

        [Fact]
        public async Task ABanWriteFailureStillReturnsRateLimited()
        {
            var store = new FakeWindowStore
            {
                Result = new PublicApiWindowResult { Available = true, Active = true, Count = 21, Exceeded = true }
            };
            var bans = new FakeBans { Throw = true };
            var service = Build(store, limit: 20, bans: bans);

            var action = await service.ObserveAsync(
                "203.0.113.5", openWindow: true, TestContext.Current.CancellationToken);

            Assert.Equal(PublicApiThrottleAction.RateLimited, action);
        }

        private static PublicApiThrottleService Build(
            FakeWindowStore store,
            int limit,
            string[]? whitelist = null,
            FakeBans? bans = null)
        {
            var settings = new FakeSettingsSnapshotProvider(
                FakeSettingsSnapshotProvider.DefaultApplication() with
                {
                    PublicApiFloodLimit = limit,
                    PublicApiFloodWhitelist = whitelist ?? []
                });

            return new PublicApiThrottleService(
                settings,
                store,
                bans ?? new FakeBans(),
                new FakeTimeProvider(Now),
                NullLogger<PublicApiThrottleService>.Instance);
        }

        private sealed class FakeWindowStore : IPublicApiWindowStore
        {
            public int Calls { get; private set; }

            public int LastLimit { get; private set; }

            public bool LastOpenWindow { get; private set; }

            public DateTimeOffset LastNow { get; private set; }

            public PublicApiWindowResult Result { get; init; } =
                new() { Available = true, Active = false, Count = 0, Exceeded = false };

            public Task<PublicApiWindowResult> ObserveAsync(
                string clientAddress,
                bool openWindow,
                int limit,
                DateTimeOffset now,
                CancellationToken cancellationToken = default)
            {
                Calls += 1;
                LastLimit = limit;
                LastOpenWindow = openWindow;
                LastNow = now;

                return Task.FromResult(Result);
            }
        }

        private sealed class FakeBans : IPublicApiBanService
        {
            public List<string> Ensured { get; } = [];

            public bool Throw { get; init; }

            public Task EnsureBanAsync(
                string clientAddress,
                CancellationToken cancellationToken = default)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("database down");
                }

                Ensured.Add(clientAddress);
                return Task.CompletedTask;
            }
        }
    }
}
