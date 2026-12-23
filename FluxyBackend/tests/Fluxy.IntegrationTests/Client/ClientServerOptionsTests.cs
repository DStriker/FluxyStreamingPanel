using System.Net;
using System.Text;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client preferred-server picker: role gate, no-store, the safe id/name allowlist,
    /// name ordering, ignored query broadening and method fences.
    /// </summary>
    public sealed class ClientServerOptionsTests : IntegrationTestBase
    {
        public ClientServerOptionsTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task OptionsAreClientOnlyNoStoreSafeOrderedAndReadOnly()
        {
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await TestDataSeeder.CreateServerAsync(
                    scope.ServiceProvider,
                    "Alpha Client Options",
                    cancellationToken: TestContext.Current.CancellationToken);
                await TestDataSeeder.CreateServerAsync(
                    scope.ServiceProvider,
                    "Zeta Client Options",
                    cancellationToken: TestContext.Current.CancellationToken);
            }

            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await anonymous.GetAsync(
                    "/client/servers/options",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-options");
                await SignInAsync(UserRole.Reseller, "seller-options", "Password1", resellerClient);

                using var response = await resellerClient.GetAsync(
                    "/client/servers/options",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "admin-options");
                await SignInAsync(UserRole.Admin, "admin-options", "Password1", adminClient);

                using var response = await adminClient.GetAsync(
                    "/client/servers/options",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            await CreateUserAsync(UserRole.Client, "viewer-options");
            await SignInAsync(UserRole.Client, "viewer-options", "Password1");

            string[] expectedNames =
            [
                "Alpha Client Options",
                MainServer.DefaultName,
                "Zeta Client Options"
            ];

            async Task<string[]> ReadOptionNamesAsync(string path)
            {
                using var response = await Client.GetAsync(
                    path,
                    TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(response);
                var rows = body.RootElement.EnumerateArray().ToList();
                Assert.Equal(expectedNames, rows.Select(row => row.GetProperty("name").GetString()).ToArray());

                foreach (var row in rows)
                {
                    Assert.Equal(
                        new[] { "id", "name" },
                        row.EnumerateObject().Select(property => property.Name).ToArray());
                    Assert.True(Guid.TryParse(row.GetProperty("id").GetString(), out _));
                    Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("name").GetString()));
                }

                return rows.Select(row => row.GetProperty("id").GetString()!).ToArray();
            }

            var firstIds = await ReadOptionNamesAsync("/client/servers/options");

            // No query parameter widens or reorders the picker.
            var confusedIds = await ReadOptionNamesAsync(
                "/client/servers/options?search=alpha&ownerId=" + Guid.NewGuid() +
                "&page=2&pageSize=1&sortBy=name&sortOrder=desc");
            Assert.Equal(firstIds, confusedIds);

            // The admin and reseller pickers keep refusing a client session.
            foreach (var path in new[] { "/admin/servers/options", "/reseller/servers/options" })
            {
                using var refused = await Client.GetAsync(path, TestContext.Current.CancellationToken);
                await AssertCodeAsync(refused, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            // Every write method on the collection/options and every method on a per-server path
            // is a bodyless, CSRF-free 405 fence.
            async Task AssertMethodNotAllowedAsync(string method, string path)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);

                if (method is "POST" or "PUT" or "PATCH")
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

            foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
            {
                await AssertMethodNotAllowedAsync(method, "/client/servers");
                await AssertMethodNotAllowedAsync(method, "/client/servers/options");
            }

            foreach (var method in new[] { "GET", "POST", "PUT", "PATCH", "DELETE" })
            {
                await AssertMethodNotAllowedAsync(method, $"/client/servers/{firstIds[0]}");
            }

            // The fences wrote nothing: the same picker answers again.
            Assert.Equal(firstIds, await ReadOptionNamesAsync("/client/servers/options"));
        }
    }
}
