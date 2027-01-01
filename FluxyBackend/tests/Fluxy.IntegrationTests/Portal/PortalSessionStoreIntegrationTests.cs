using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// Redis portal session store semantics through its Core contract: rotation, constant-time
    /// hash mismatch, pending misuse annulment, activation/binding, subscription binding,
    /// pending-only annulment, post-validation TTL refresh and old-token safety.
    /// </summary>
    public sealed class PortalSessionStoreIntegrationTests : IntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:51";

        public PortalSessionStoreIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task RotationInspectionUseActivationBindingAndTtlFollowTheStateMachine()
        {
            var ct = TestContext.Current.CancellationToken;
            var subscriptionId = Guid.NewGuid();
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IPortalSessionStore>();

            await store.RotateAsync(Mac, PortalTokens.Hash("one"), subscriptionId, TimeSpan.FromMinutes(10), ct);

            using var redis = await ConnectAsync();
            var database = redis.GetDatabase();
            var key = "fluxy:portal:session:" + Mac;

            Assert.True(await database.KeyExistsAsync(key));
            Assert.Equal(PortalTokens.Hash("one"), (await database.HashGetAsync(key, "hash")).ToString());
            Assert.Equal("pending", (await database.HashGetAsync(key, "state")).ToString());
            Assert.Equal(string.Empty, (await database.HashGetAsync(key, "stb")).ToString());
            Assert.Equal(subscriptionId.ToString("D"), (await database.HashGetAsync(key, "sub")).ToString());
            Assert.True(await database.KeyTimeToLiveAsync(key) > TimeSpan.FromMinutes(9));

            var pending = await store.InspectAsync(Mac, PortalTokens.Hash("one"), "get_profile", ct);
            Assert.Equal(PortalSessionState.PendingForProfile, pending.State);
            Assert.Equal(subscriptionId, pending.SubscriptionId);

            var wrongAction = await store.InspectAsync(Mac, PortalTokens.Hash("one"), "get_modules", ct);
            Assert.Equal(PortalSessionState.PendingWrongAction, wrongAction.State);

            var wrongHash = await store.InspectAsync(Mac, PortalTokens.Hash("two"), "get_profile", ct);
            Assert.Equal(PortalSessionState.InvalidHash, wrongHash.State);

            // Wrong token never deletes the current session.
            var wrongUse = await store.UseAsync(Mac, PortalTokens.Hash("two"), "portal:stb:get_modules", ct);
            Assert.Equal(PortalSessionState.InvalidHash, wrongUse.State);
            Assert.True(await database.KeyExistsAsync(key));

            // A pending token used for get_profile stays pending.
            var pendingUse = await store.UseAsync(Mac, PortalTokens.Hash("one"), "get_profile", ct);
            Assert.Equal(PortalSessionState.PendingForProfile, pendingUse.State);
            Assert.Equal(subscriptionId, pendingUse.SubscriptionId);
            Assert.True(await database.KeyExistsAsync(key));

            // Activation profiles, binds the device hash and refreshes TTL; the subscription id
            // stays bound.
            await database.KeyExpireAsync(key, TimeSpan.FromSeconds(5));
            var deviceHash = PortalTokens.HashDeviceIdentity("ABC123");
            var activated = await store.ActivateProfileAsync(
                Mac,
                PortalTokens.Hash("one"),
                deviceHash,
                TimeSpan.FromMinutes(10),
                ct);
            Assert.Equal(PortalSessionState.Activated, activated.State);
            Assert.Equal(deviceHash, activated.BoundDeviceHash);
            Assert.Equal(subscriptionId, activated.SubscriptionId);
            Assert.Equal("profiled", (await database.HashGetAsync(key, "state")).ToString());
            Assert.Equal(deviceHash, (await database.HashGetAsync(key, "stb")).ToString());
            Assert.Equal(subscriptionId.ToString("D"), (await database.HashGetAsync(key, "sub")).ToString());
            Assert.True(await database.KeyTimeToLiveAsync(key) > TimeSpan.FromMinutes(9));

            // Delete-if-current is pending-only: a concurrent activation is never annulled by a
            // stale pending-failure path using the same token.
            await store.DeleteIfCurrentAsync(Mac, PortalTokens.Hash("one"), ct);
            Assert.True(await database.KeyExistsAsync(key));
            Assert.Equal("profiled", (await database.HashGetAsync(key, "state")).ToString());

            // Profiled use returns the session without refreshing TTL.
            await database.KeyExpireAsync(key, TimeSpan.FromSeconds(30));
            var used = await store.UseAsync(Mac, PortalTokens.Hash("one"), "portal:itv:get_all_channels", ct);
            Assert.Equal(PortalSessionState.Profiled, used.State);
            Assert.Equal(deviceHash, used.BoundDeviceHash);
            Assert.Equal(subscriptionId, used.SubscriptionId);
            Assert.True(await database.KeyTimeToLiveAsync(key) <= TimeSpan.FromSeconds(30));

            // Refresh applies only to a matching profiled session; wrong/pending never refresh.
            Assert.False(await store.RefreshAsync(Mac, PortalTokens.Hash("old"), TimeSpan.FromMinutes(20), ct));
            Assert.True(await database.KeyTimeToLiveAsync(key) <= TimeSpan.FromSeconds(30));
            Assert.True(await store.RefreshAsync(Mac, PortalTokens.Hash("one"), TimeSpan.FromMinutes(20), ct));
            Assert.True(await database.KeyTimeToLiveAsync(key) > TimeSpan.FromMinutes(19));

            var stale = await store.UseAsync(Mac, PortalTokens.Hash("old"), "portal:itv:get_all_channels", ct);
            Assert.NotEqual(PortalSessionState.Profiled, stale.State);
            Assert.True(await database.KeyExistsAsync(key));

            // Re-activation of an already profiled session is a profiled refresh.
            var again = await store.ActivateProfileAsync(Mac, PortalTokens.Hash("one"), null, TimeSpan.FromMinutes(10), ct);
            Assert.Equal(PortalSessionState.Profiled, again.State);
            Assert.Equal(deviceHash, again.BoundDeviceHash);
            Assert.Equal(subscriptionId, again.SubscriptionId);

            // Delete-if-current deletes the matching token only while it is still pending.
            await store.DeleteIfCurrentAsync(Mac, PortalTokens.Hash("one"), ct);
            Assert.True(await database.KeyExistsAsync(key));

            await store.RotateAsync(Mac, PortalTokens.Hash("fresh"), subscriptionId, TimeSpan.FromMinutes(10), ct);
            Assert.False(await store.RefreshAsync(Mac, PortalTokens.Hash("fresh"), TimeSpan.FromMinutes(20), ct));
            await store.DeleteIfCurrentAsync(Mac, PortalTokens.Hash("fresh"), ct);
            Assert.False(await database.KeyExistsAsync(key));

            // Pending misuse annuls only the current pending key (atomic delete).
            await store.RotateAsync(Mac, PortalTokens.Hash("fresh2"), subscriptionId, TimeSpan.FromMinutes(10), ct);
            var misuse = await store.UseAsync(Mac, PortalTokens.Hash("fresh2"), "portal:stb:get_modules", ct);
            Assert.Equal(PortalSessionState.Annulled, misuse.State);
            Assert.False(await database.KeyExistsAsync(key));

            // An old token presented after a newer handshake never deletes the newer session.
            await store.RotateAsync(Mac, PortalTokens.Hash("newer"), subscriptionId, TimeSpan.FromMinutes(10), ct);
            var old = await store.UseAsync(Mac, PortalTokens.Hash("fresh2"), "get_profile", ct);
            Assert.NotEqual(PortalSessionState.Profiled, old.State);
            Assert.Equal(PortalTokens.Hash("newer"), (await database.HashGetAsync(key, "hash")).ToString());
        }

        private async Task<StackExchange.Redis.IConnectionMultiplexer> ConnectAsync()
        {
            var options = StackExchange.Redis.ConfigurationOptions.Parse(Fixture.RedisConnectionString);
            options.AllowAdmin = true;
            options.AbortOnConnectFail = false;

            return await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(options);
        }
    }
}
