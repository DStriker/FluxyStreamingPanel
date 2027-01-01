using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// MAG watchdog events mapped to the Xtream wire contract: send_msg, play_channel,
    /// reload_portal, reboot, cut_off, cut_on, single-use non-confirm delivery, confirm no-oracle
    /// and subscription isolation.
    /// </summary>
    public sealed class PortalWatchdogIntegrationTests : PortalIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:21";
        private const string OtherMac = "AA:BB:CC:DD:EE:22";

        public PortalWatchdogIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task WatchdogDeliversMapsAndConfirmsEventsWithSubscriptionIsolation()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var category = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var alpha = await CreateVideoStreamAsync(category, "Alpha");
            var beta = await CreateVideoStreamAsync(category, "Beta");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, alpha, beta);

            var subscription = await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            var otherSubscription = await SeedPortalSubscriptionAsync(OtherMac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            async Task<JsonElement> GetEventsAsync(string? activeId = null)
            {
                var extra = activeId is null ? null : "event_active_id=" + activeId;
                using var response = await SendPortalAsync(
                    "watchdog", "get_events", Mac, token, extra, tokenAsBearer: true, cancellationToken: ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                return (await PortalJsAsync(response, ct)).GetProperty("data").Clone();
            }

            async Task ConfirmAsync(string? activeId)
            {
                var extra = activeId is null ? null : "event_active_id=" + activeId;
                using var response = await SendPortalAsync(
                    "watchdog", "confirm_event", Mac, token, extra, tokenAsBearer: true, cancellationToken: ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True((await PortalJsAsync(response, ct)).GetBoolean());
            }

            async Task<short> EventStatusAsync(Guid id)
                => await ExecuteScalarAsync<short>(
                    "select status from mag_events where id = @id",
                    ct,
                    ("@id", id));

            // Empty queue.
            using (var empty = await SendPortalAsync("watchdog", "get_events", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(empty, ct);
                Assert.Equal(0, js.GetProperty("data").GetProperty("msgs").GetInt32());
            }

            await CreateAdminAndSignInAsync();

            // sendMessage: stays unconfirmed until confirm_event.
            var messageId = await SendMagEventAsync(subscription, "sendMessage", "Hello there", rebootAfterOk: true);
            var eventData = await GetEventsAsync();
            Assert.Equal(1, eventData.GetProperty("msgs").GetInt32());
            Assert.Equal(messageId.ToString(), eventData.GetProperty("id").GetString());
            Assert.Equal("send_msg", eventData.GetProperty("event").GetString());
            Assert.Equal("Hello there", eventData.GetProperty("msg").GetString());
            Assert.Equal(1, eventData.GetProperty("need_confirm").GetInt32());
            Assert.Equal(1, eventData.GetProperty("reboot_after_ok").GetInt32());
            Assert.Equal(0, eventData.GetProperty("anec").GetInt32());
            Assert.Equal(0, eventData.GetProperty("vclub").GetInt32());
            Assert.False(string.IsNullOrEmpty(eventData.GetProperty("send_time").GetString()));

            Assert.Equal((short)0, await EventStatusAsync(messageId));

            // event_active_id excludes the client's currently active event.
            var excluded = await GetEventsAsync(messageId.ToString());
            Assert.Equal(0, excluded.GetProperty("msgs").GetInt32());

            await ConfirmAsync(messageId.ToString());
            Assert.Equal((short)1, await EventStatusAsync(messageId));

            var afterConfirm = await GetEventsAsync();
            Assert.Equal(0, afterConfirm.GetProperty("msgs").GetInt32());

            // Unknown/foreign/missing confirm ids are idempotent no-ops returning js:true.
            var foreignId = await SendMagEventAsync(otherSubscription, "rebootDevice");
            await ConfirmAsync(foreignId.ToString());
            await ConfirmAsync(Guid.NewGuid().ToString());
            await ConfirmAsync(null);
            Assert.Equal((short)0, await EventStatusAsync(foreignId));

            // Forced confirm flag on a non-send event is still ignored per design D5: need_confirm
            // is 0 and the event is marked Confirmed on delivery (single-use).
            var forcedId = await SendMagEventAsync(subscription, "reloadPortal", needConfirm: true);
            var forced = await GetEventsAsync();
            Assert.Equal(1, forced.GetProperty("msgs").GetInt32());
            Assert.Equal(forcedId.ToString(), forced.GetProperty("id").GetString());
            Assert.Equal("reload_portal", forced.GetProperty("event").GetString());
            Assert.Equal(0, forced.GetProperty("need_confirm").GetInt32());
            Assert.Equal((short)1, await EventStatusAsync(forcedId));
            Assert.Equal(0, (await GetEventsAsync()).GetProperty("msgs").GetInt32());

            // Non-confirm operations map to their wire names and are single-use on delivery.
            foreach (var (operation, wire) in new[]
            {
                ("reloadPortal", "reload_portal"),
                ("rebootDevice", "reboot"),
                ("closePortal", "cut_off"),
                ("resetStbLock", "cut_on")
            })
            {
                var id = await SendMagEventAsync(subscription, operation);
                var delivered = await GetEventsAsync();

                Assert.Equal(1, delivered.GetProperty("msgs").GetInt32());
                Assert.Equal(id.ToString(), delivered.GetProperty("id").GetString());
                Assert.Equal(wire, delivered.GetProperty("event").GetString());
                Assert.Equal(string.Empty, delivered.GetProperty("msg").GetString());
                Assert.Equal(0, delivered.GetProperty("need_confirm").GetInt32());
                Assert.Equal((short)1, await EventStatusAsync(id));

                var next = await GetEventsAsync();
                Assert.Equal(0, next.GetProperty("msgs").GetInt32());
            }

            // play_channel carries the 1-based all-channel number of a visible running stream.
            var playId = await SendMagEventAsync(subscription, "playChannel", alpha.ToString());
            var played = await GetEventsAsync();
            Assert.Equal(1, played.GetProperty("msgs").GetInt32());
            Assert.Equal(playId.ToString(), played.GetProperty("id").GetString());
            Assert.Equal("play_channel", played.GetProperty("event").GetString());
            Assert.Equal("1", played.GetProperty("msg").GetString());
            Assert.Equal(0, played.GetProperty("need_confirm").GetInt32());
            Assert.Equal((short)1, await EventStatusAsync(playId));

            // An invisible target is confirmed and skipped without delivery.
            var hiddenPlayId = await SendMagEventAsync(subscription, "playChannel", Guid.NewGuid().ToString());
            var skipped = await GetEventsAsync();
            Assert.Equal(0, skipped.GetProperty("msgs").GetInt32());
            Assert.Equal((short)1, await EventStatusAsync(hiddenPlayId));

            // The other subscription's event is still unconfirmed and never delivered to this MAC.
            Assert.Equal((short)0, await EventStatusAsync(foreignId));
        }
    }
}
