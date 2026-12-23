using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client tariff plans surface: scoped to the caller's current group, name-sorted only,
    /// with the safe allowlist, no-store and 405 fences.
    /// </summary>
    public sealed class ClientTariffPlansTests : IntegrationTestBase
    {
        private static readonly string[] ForbiddenKeys =
        [
            "cost",
            "userGroupIds",
            "userGroupCount",
            "bouquetIds",
            "bouquetCount",
            "strictStbDeviceId",
            "allowRestream",
            "allowMultipleCountries",
            "createdAt",
            "updatedAt"
        ];

        public ClientTariffPlansTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task OnlyPlansAvailableToTheCallersCurrentGroupAreVisible()
        {
            await CreateAndSignInClientAsync("viewer-plans");

            var clientBouquet = await CreateBouquetAsync("Client Package");
            var resellerBouquet = await CreateBouquetAsync("Reseller Package");

            var alpha = await CreatePlanAsync(
                "Client Plan Alpha",
                [BaseUserGroups.Clients],
                [clientBouquet],
                cost: 987654,
                isTrial: true,
                durationValue: 7,
                durationUnit: TariffPlanDurationUnit.Days,
                supportsMag: false,
                outputHls: false,
                maxConnections: 9);
            var beta = await CreatePlanAsync(
                "Client Plan Beta",
                [BaseUserGroups.Clients, BaseUserGroups.Resellers],
                [],
                cost: 111111);
            var hidden = await CreatePlanAsync(
                "Reseller Only Plan",
                [BaseUserGroups.Resellers],
                [resellerBouquet],
                cost: 222222);

            using var response = await Client.GetAsync(
                "/client/tariff-plans",
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            AssertExactKeys(root, "items", "total", "page", "pageSize");
            Assert.Equal(2, root.GetProperty("total").GetInt32());

            var rows = root.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, rows.Count);

            var ids = rows.Select(row => Guid.Parse(row.GetProperty("id").GetString()!)).ToArray();
            Assert.Contains(alpha, ids);
            Assert.Contains(beta, ids);
            Assert.DoesNotContain(hidden, ids);

            var alphaRow = rows.Single(row =>
                Guid.Parse(row.GetProperty("id").GetString()!) == alpha);

            AssertExactKeys(
                alphaRow,
                "id",
                "name",
                "isTrial",
                "durationValue",
                "durationUnit",
                "supportsM3u",
                "supportsMag",
                "supportsEnigma2",
                "outputMpegTs",
                "outputHls",
                "maxConnections",
                "bouquetNames");

            Assert.Equal("Client Plan Alpha", alphaRow.GetProperty("name").GetString());
            Assert.True(alphaRow.GetProperty("isTrial").GetBoolean());
            Assert.Equal(7, alphaRow.GetProperty("durationValue").GetInt32());
            Assert.Equal("days", alphaRow.GetProperty("durationUnit").GetString());
            Assert.True(alphaRow.GetProperty("supportsM3u").GetBoolean());
            Assert.False(alphaRow.GetProperty("supportsMag").GetBoolean());
            Assert.True(alphaRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.True(alphaRow.GetProperty("outputMpegTs").GetBoolean());
            Assert.False(alphaRow.GetProperty("outputHls").GetBoolean());
            Assert.Equal(9, alphaRow.GetProperty("maxConnections").GetInt32());
            Assert.Equal(
                new[] { "Client Package" },
                alphaRow.GetProperty("bouquetNames").EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());

            var raw = root.GetRawText();
            Assert.DoesNotContain("Reseller Only Plan", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(hidden.ToString(), raw, StringComparison.Ordinal);
            Assert.DoesNotContain("987654", raw, StringComparison.Ordinal);
            AssertNoForbiddenKeys(root);
        }

        [Fact]
        public async Task SortByCostOrCreatedAtIsRefusedAndNameOrderWorks()
        {
            await CreateAndSignInClientAsync("viewer-sort");
            await CreatePlanAsync("Bravo Plan", [BaseUserGroups.Clients], []);
            await CreatePlanAsync("Alpha Plan", [BaseUserGroups.Clients], []);

            using (var asc = await Client.GetAsync(
                "/client/tariff-plans?sortBy=name&sortOrder=asc",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, asc.StatusCode);
                using var body = await ReadJsonAsync(asc);
                Assert.Equal(
                    new[] { "Alpha Plan", "Bravo Plan" },
                    body.RootElement.GetProperty("items").EnumerateArray()
                        .Select(item => item.GetProperty("name").GetString())
                        .ToArray());
            }

            using (var desc = await Client.GetAsync(
                "/client/tariff-plans?sortBy=name&sortOrder=desc&page=1&pageSize=1",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, desc.StatusCode);
                using var body = await ReadJsonAsync(desc);
                var root = body.RootElement;
                Assert.Equal(2, root.GetProperty("total").GetInt32());
                Assert.Equal(1, root.GetProperty("items").GetArrayLength());
                Assert.Equal(
                    "Bravo Plan",
                    root.GetProperty("items")[0].GetProperty("name").GetString());
            }

            foreach (var banned in new[] { "cost", "createdAt" })
            {
                using var response = await Client.GetAsync(
                    "/client/tariff-plans?sortBy=" + banned,
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(response, "sortBy");
            }

            using var bad = await Client.GetAsync(
                "/client/tariff-plans?page=0&pageSize=1001&search=" + new string('x', 201) +
                "&sortBy=name&sortOrder=side",
                TestContext.Current.CancellationToken);
            await AssertCodeAsync(bad, HttpStatusCode.BadRequest, "validation_failed");
            await AssertErrorKeysAsync(bad, "page", "pageSize", "search", "sortOrder");
        }

        [Fact]
        public async Task AnonymousIsRefusedAndResellerAndAdminAreRefusedByTheRoleGate()
        {
            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await anonymous.GetAsync(
                    "/client/tariff-plans",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-plans");
                await SignInAsync(UserRole.Reseller, "seller-plans", "Password1", resellerClient);

                using var response = await resellerClient.GetAsync(
                    "/client/tariff-plans",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "operator-plans");
                await SignInAsync(UserRole.Admin, "operator-plans", "Password1", adminClient);

                using var response = await adminClient.GetAsync(
                    "/client/tariff-plans",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task EveryFenceAnswersMethodNotAllowedWithoutCsrf()
        {
            await CreateAndSignInClientAsync("viewer-plans-fence");
            var plan = await CreatePlanAsync("Fence Plan", [BaseUserGroups.Clients], []);

            var cancellationToken = TestContext.Current.CancellationToken;
            var all = new[] { "GET", "POST", "PUT", "PATCH", "DELETE" };
            var writes = new[] { "POST", "PUT", "PATCH", "DELETE" };

            foreach (var verb in writes)
            {
                using var collectionRequest = new HttpRequestMessage(
                    new HttpMethod(verb),
                    "/client/tariff-plans");

                if (verb is "POST" or "PUT" or "PATCH")
                {
                    collectionRequest.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var collectionResponse = await Client.SendAsync(
                    collectionRequest,
                    cancellationToken);
                await AssertCodeAsync(
                    collectionResponse,
                    HttpStatusCode.MethodNotAllowed,
                    "method_not_allowed");
            }

            foreach (var verb in all)
            {
                using var planRequest = new HttpRequestMessage(
                    new HttpMethod(verb),
                    $"/client/tariff-plans/{plan}");

                if (verb is "POST" or "PUT" or "PATCH")
                {
                    planRequest.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var planResponse = await Client.SendAsync(planRequest, cancellationToken);
                await AssertCodeAsync(
                    planResponse,
                    HttpStatusCode.MethodNotAllowed,
                    "method_not_allowed");
            }
        }

        private async Task<Guid> CreateAndSignInClientAsync(string username)
        {
            var id = await CreateUserAsync(UserRole.Client, username);
            await SignInAsync(UserRole.Client, username, "Password1");

            return id;
        }

        private async Task<Guid> CreateBouquetAsync(string name)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await bouquets.AddAsync(
                new NewBouquet { Name = name },
                1,
                TestContext.Current.CancellationToken);

            await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);

            return id;
        }

        private async Task<Guid> CreatePlanAsync(
            string name,
            IReadOnlyList<Guid> groupIds,
            IReadOnlyList<Guid> bouquetIds,
            int cost = 0,
            bool isTrial = false,
            int durationValue = 1,
            TariffPlanDurationUnit durationUnit = TariffPlanDurationUnit.Months,
            bool supportsMag = true,
            bool outputHls = true,
            int maxConnections = 2)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            var plans = scope.ServiceProvider.GetRequiredService<ITariffPlanRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await plans.AddAsync(
                new NewTariffPlan
                {
                    Name = name,
                    IsTrial = isTrial,
                    Cost = cost,
                    DurationValue = durationValue,
                    DurationUnit = durationUnit,
                    SupportsM3u = true,
                    SupportsMag = supportsMag,
                    SupportsEnigma2 = true,
                    OutputMpegTs = true,
                    OutputHls = outputHls,
                    StrictStbDeviceId = true,
                    AllowRestream = true,
                    MaxConnections = maxConnections,
                    AllowMultipleCountries = false
                },
                groupIds,
                bouquetIds,
                TestContext.Current.CancellationToken);

            await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);

            return id;
        }

        private static async Task AssertErrorKeysAsync(
            HttpResponseMessage response,
            params string[] expected)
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

        private static void AssertExactKeys(JsonElement element, params string[] expected)
        {
            Assert.Equal(JsonValueKind.Object, element.ValueKind);

            var actual = element.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                actual);
        }

        private static void AssertNoForbiddenKeys(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(property.Name, ForbiddenKeys, StringComparer.Ordinal);
                        AssertNoForbiddenKeys(property.Value);
                    }

                    break;

                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        AssertNoForbiddenKeys(item);
                    }

                    break;
            }
        }
    }
}
