using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client playlist-id generator: role and CSRF gates, unused 32-hex values, no writes,
    /// method fences and acceptance of the minted value by the bounded PATCH.
    /// </summary>
    public sealed class ClientPlaylistIdTests : IntegrationTestBase
    {
        private int _planCount;

        public ClientPlaylistIdTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task MintRequiresRoleAndCsrfReturnsUniqueUnusedHexAndFeedsPatchWithoutWriting()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-mint");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-mint");
            var allPlan = await CreatePlanAsync("All services mint");
            var originalPlaylist = Playlist("a");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: originalPlaylist,
                magMac: "AA:BB:CC:DD:EE:71");

            // Anonymous and wrong roles never reach the mint.
            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await PostJsonAsync(
                    "/client/subscriptions/playlist-id",
                    new { },
                    csrfToken: null,
                    client: anonymous);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-mint");
                await SignInAsync(UserRole.Reseller, "seller-mint", "Password1", resellerClient);

                using var response = await PostJsonAsync(
                    "/client/subscriptions/playlist-id",
                    new { },
                    csrfToken: null,
                    client: resellerClient);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "admin-mint");
                await SignInAsync(UserRole.Admin, "admin-mint", "Password1", adminClient);

                using var response = await PostJsonAsync(
                    "/client/subscriptions/playlist-id",
                    new { },
                    csrfToken: null,
                    client: adminClient);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            await SignInAsync(UserRole.Client, "viewer-mint", "Password1");

            using (var unsigned = await PostJsonAsync(
                "/client/subscriptions/playlist-id",
                new { }))
            {
                await AssertCodeAsync(unsigned, HttpStatusCode.BadRequest, "csrf_invalid");
            }

            await using var connection = await Fixture.OpenConnectionAsync();
            var countBefore = await CountSubscriptionsAsync(connection);
            var stampBefore = await ReadStampsAsync(connection, id);
            var auditBefore = await CountUserLogsAsync(connection);
            var csrf = await GetCsrfTokenAsync();

            string firstMinted;
            using (var first = await PostJsonAsync(
                "/client/subscriptions/playlist-id",
                new { },
                csrf))
            {
                // The mint has its own success shape, not an update envelope.
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
                Assert.True(first.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(first);
                Assert.Equal(
                    new[] { "playlistId" },
                    body.RootElement.EnumerateObject().Select(property => property.Name).ToArray());
                firstMinted = body.RootElement.GetProperty("playlistId").GetString()!;
                Assert.Matches("^[0-9a-f]{32}$", firstMinted);
                Assert.NotEqual(originalPlaylist, firstMinted);
            }

            string secondMinted;
            using (var second = await PostJsonAsync(
                "/client/subscriptions/playlist-id",
                new { },
                csrf))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
                Assert.True(second.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(second);
                Assert.Equal(
                    new[] { "playlistId" },
                    body.RootElement.EnumerateObject().Select(property => property.Name).ToArray());
                secondMinted = body.RootElement.GetProperty("playlistId").GetString()!;
                Assert.Matches("^[0-9a-f]{32}$", secondMinted);
                Assert.NotEqual(firstMinted, secondMinted);
                Assert.NotEqual(originalPlaylist, secondMinted);
            }

            Assert.Equal(countBefore, await CountSubscriptionsAsync(connection));
            Assert.Equal(stampBefore.CreatedAt, (await ReadStampsAsync(connection, id)).CreatedAt);
            Assert.Equal(stampBefore.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));

            await using (var command = new NpgsqlCommand(
                "select count(*) from subscriptions where playlist_id in (@first, @second)",
                connection))
            {
                command.Parameters.AddWithValue("first", firstMinted);
                command.Parameters.AddWithValue("second", secondMinted);
                Assert.Equal(
                    0L,
                    await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
            }

            // GET/PUT/PATCH/DELETE on the mint address and POST on the collection stay 405 fences.
            foreach (var method in new[] { "GET", "PUT", "PATCH", "DELETE" })
            {
                using var request = new HttpRequestMessage(
                    new HttpMethod(method),
                    "/client/subscriptions/playlist-id");

                if (method is "PUT" or "PATCH")
                {
                    request.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var response = await Client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            }

            // One small step inside the access token's clock skew: the fixture clock is shared by
            // the whole integration collection, so the suite keeps its total advance bounded.
            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));

            using (var patched = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { playlistId = firstMinted },
                csrf))
            {
                await AssertCodeAsync(patched, HttpStatusCode.OK, "subscription_updated");
            }

            var afterGenerated = await ReadSubscriptionAsync(id);
            Assert.Equal(firstMinted, afterGenerated.GetProperty("playlistId").GetString());
            var afterGeneratedStamp = await ReadStampsAsync(connection, id);
            Assert.Equal(stampBefore.CreatedAt, afterGeneratedStamp.CreatedAt);
            Assert.True(afterGeneratedStamp.UpdatedAt > stampBefore.UpdatedAt);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
            Assert.Equal(countBefore, await CountSubscriptionsAsync(connection));

            // A malformed manual playlist value is still refused as before; a valid manual value
            // is still accepted (admin/reseller parity).
            using (var refused = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { playlistId = "not-32-hex" },
                csrf))
            {
                await AssertCodeAsync(refused, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(refused, "playlistId");
            }

            Assert.Equal(
                afterGeneratedStamp.UpdatedAt,
                (await ReadStampsAsync(connection, id)).UpdatedAt);

            var manualPlaylist = Playlist("b");

            using (var manual = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { playlistId = manualPlaylist },
                csrf))
            {
                await AssertCodeAsync(manual, HttpStatusCode.OK, "subscription_updated");
            }

            Assert.Equal(
                manualPlaylist,
                (await ReadSubscriptionAsync(id)).GetProperty("playlistId").GetString());

            // The mint itself still writes nothing after the row has been edited.
            var editedStamp = await ReadStampsAsync(connection, id);

            using (var later = await PostJsonAsync(
                "/client/subscriptions/playlist-id",
                new { },
                csrf))
            {
                Assert.Equal(HttpStatusCode.OK, later.StatusCode);
                Assert.True(later.Headers.CacheControl?.NoStore);
            }

            Assert.Equal(editedStamp.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);
            Assert.Equal(countBefore, await CountSubscriptionsAsync(connection));
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
        }

        private async Task<Guid> CreatePlanAsync(string name)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateTariffPlanAsync(
                scope.ServiceProvider,
                $"{name} {++_planCount}",
                supportsM3u: true,
                supportsMag: true,
                supportsEnigma2: true,
                isTrial: false,
                TestContext.Current.CancellationToken);
        }

        private async Task<Guid> ArrangeSubscriptionAsync(
            Guid ownerId,
            Guid issuerId,
            Guid? tariffPlanId = null,
            string? playlistId = null,
            string? magMac = null)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                issuerId,
                TestContext.Current.CancellationToken,
                magMac: magMac,
                tariffPlanId: tariffPlanId,
                playlistId: playlistId);
        }

        private async Task<JsonElement> ReadSubscriptionAsync(Guid id)
        {
            using var response = await Client.GetAsync(
                $"/client/subscriptions/{id}",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            return body.RootElement.Clone();
        }

        private static async Task<int> CountSubscriptionsAsync(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from subscriptions",
                connection);

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        }

        private static async Task<int> CountUserLogsAsync(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from user_logs",
                connection);

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        }

        private static async Task<(DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)> ReadStampsAsync(
            NpgsqlConnection connection,
            Guid id)
        {
            await using var command = new NpgsqlCommand(
                "select created_at, updated_at from subscriptions where id = @id",
                connection);
            command.Parameters.AddWithValue("id", id);

            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));

            return (
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetFieldValue<DateTimeOffset>(1));
        }

        private static async Task AssertErrorKeysAsync(HttpResponseMessage response, params string[] expected)
        {
            using var body = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(
                body,
                cancellationToken: TestContext.Current.CancellationToken);

            var keys = document.RootElement.GetProperty("errors").EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                keys);
        }

        private static string Playlist(string suffix)
            => "0123456789abcdef0123456789abcde" + suffix;
    }
}
