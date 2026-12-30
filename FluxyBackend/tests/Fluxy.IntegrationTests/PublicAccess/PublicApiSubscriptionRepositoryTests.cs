using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.PublicAccess
{
    /// <summary>
    /// Repository integration for the shared public subscription resolution and the atomic pin
    /// operations: playlist/MAC/token lookup, plan/no-plan effective facts, conditional pins,
    /// clearing and re-pinning.
    /// </summary>
    public sealed class PublicApiSubscriptionRepositoryTests : PublicApiIntegrationTestBase
    {
        public PublicApiSubscriptionRepositoryTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ResolvesByPlaylistMacAndTokenWithStoredAndPlanFacts()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            Guid subscriptionId;
            Guid ownerId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                ownerId = await TestDataSeeder.CreateUserAsync(
                    services,
                    "owner-" + playlistId[..12],
                    "Password1",
                    UserRole.Client,
                    cancellationToken: ct);

                var planId = await TestDataSeeder.CreateTariffPlanAsync(services, "Public plan", cancellationToken: ct);
                await ExecuteSqlAsync(
                    "update tariff_plans set allow_multiple_countries = false, strict_stb_device_id = true, is_trial = true where id = @id",
                    ct,
                    ("@id", planId));

                subscriptionId = await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    ownerId,
                    ownerId,
                    ct,
                    magMac: "AA:BB:CC:DD:EE:FF",
                    ipWhitelist: ["203.0.113.0/24"],
                    userAgentWhitelist: ["AllowedBot/1.0"],
                    isIspLock: true,
                    isCountryLock: false,
                    isStbLock: false,
                    tariffPlanId: planId,
                    playlistId: playlistId);

                await ExecuteSqlAsync(
                    "update subscriptions set play_token = @token where id = @id",
                    ct,
                    ("@token", "play-token-1"),
                    ("@id", subscriptionId));

                var repository = services.GetRequiredService<ISubscriptionRepository>();

                var byPlaylist = await repository.GetPublicAccessAsync(playlistId, null, null, ct);
                Assert.NotNull(byPlaylist);
                Assert.Equal(subscriptionId, byPlaylist.Id);
                Assert.True(byPlaylist.HasPlan);
                Assert.False(byPlaylist.AllowMultipleCountries);
                Assert.True(byPlaylist.StrictStbDeviceId);
                Assert.True(byPlaylist.EffectiveTrial);
                Assert.Equal(["203.0.113.0/24"], byPlaylist.IpWhitelist);
                Assert.Equal(["AllowedBot/1.0"], byPlaylist.UserAgentWhitelist);
                Assert.True(byPlaylist.IsIspLock);
                Assert.False(byPlaylist.IsCountryLock);

                var byMac = await repository.GetPublicAccessAsync(null, "AA:BB:CC:DD:EE:FF", null, ct);
                Assert.NotNull(byMac);
                Assert.Equal(subscriptionId, byMac.Id);

                var byToken = await repository.GetPublicAccessAsync(null, null, "play-token-1", ct);
                Assert.NotNull(byToken);
                Assert.Equal(subscriptionId, byToken.Id);

                Assert.Null(await repository.GetPublicAccessAsync("00000000000000000000000000000000", null, null, ct));
            }
        }

        [Fact]
        public async Task PlanLessSubscriptionUsesStoredFlagsAndNullPlanFacts()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            await SeedSubscriptionAsync(
                services,
                playlistId,
                ct,
                isCountryLock: true,
                isIspLock: true,
                isStbLock: true);

            var row = await services
                .GetRequiredService<ISubscriptionRepository>()
                .GetPublicAccessAsync(playlistId, null, null, ct);

            Assert.NotNull(row);
            Assert.False(row.HasPlan);
            Assert.Null(row.AllowMultipleCountries);
            Assert.Null(row.StrictStbDeviceId);
            Assert.True(row.IsCountryLock);
            Assert.True(row.IsIspLock);
            Assert.True(row.IsStbLock);
        }

        [Fact]
        public async Task PinsOnlyFillNullColumnsAndCanBeClearedAndRePinned()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            Guid subscriptionId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                subscriptionId = await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
            }

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<ISubscriptionRepository>();

                var first = await repository.SetPinsIfUnsetAsync(subscriptionId, "DE", "Provider A", ct);
                Assert.Equal(("DE", "Provider A"), (first.CountryCode, first.Isp));

                // Concurrent/second writers cannot overwrite an already-set column.
                var second = await repository.SetPinsIfUnsetAsync(subscriptionId, "US", "Provider B", ct);
                Assert.Equal(("DE", "Provider A"), (second.CountryCode, second.Isp));

                var third = await repository.SetPinsIfUnsetAsync(subscriptionId, null, "Provider C", ct);
                Assert.Equal(("DE", "Provider A"), (third.CountryCode, third.Isp));

                await repository.ClearPinsAsync(subscriptionId, clearCountry: true, clearIsp: false, ct);
                var clearedCountry = await ReadPinsAsync(subscriptionId, ct);
                Assert.Equal(((string?)null, "Provider A"), clearedCountry);

                await repository.ClearPinsAsync(subscriptionId, clearCountry: true, clearIsp: true, ct);
                Assert.Equal(((string?)null, (string?)null), await ReadPinsAsync(subscriptionId, ct));

                var rePinned = await repository.SetPinsIfUnsetAsync(subscriptionId, "FR", "Provider D", ct);
                Assert.Equal(("FR", "Provider D"), (rePinned.CountryCode, rePinned.Isp));
            }
        }

        [Fact]
        public async Task ConcurrentPinWritersConvergeOnTheFirstValue()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            Guid subscriptionId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                subscriptionId = await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
            }

            var writers = Enumerable.Range(0, 6)
                .Select(index => Task.Run(async () =>
                {
                    await using var scope = Fixture.Factory.Services.CreateAsyncScope();
                    var repository = scope.ServiceProvider.GetRequiredService<ISubscriptionRepository>();

                    return await repository.SetPinsIfUnsetAsync(
                        subscriptionId,
                        index % 2 == 0 ? "DE" : "US",
                        null,
                        ct);
                }, ct))
                .ToArray();

            var results = await Task.WhenAll(writers);
            Assert.All(results, pins => Assert.NotNull(pins.CountryCode));
            Assert.Single(results.Select(pins => pins.CountryCode).Distinct());
        }
    }
}
