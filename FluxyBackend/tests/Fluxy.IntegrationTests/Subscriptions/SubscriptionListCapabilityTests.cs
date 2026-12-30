using System.Net;
using System.Text.Json;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Subscriptions
{
    /// <summary>
    /// The additive effective output-formats and capability projection on the admin, reseller and
    /// client subscription lists: plan output formats win over dormant stored ones, plan-less rows
    /// report their stored formats, and the client item carries the effective support flags plus
    /// the plan-presence flag the playlist download modal gates on.
    /// </summary>
    public sealed class SubscriptionListCapabilityTests : IntegrationTestBase
    {
        public SubscriptionListCapabilityTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AdminListProjectsEffectiveOutputFormatsForPlanPlanlessAndMagOnlyRows()
        {
            var ct = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();

            var owner = await CreateUserAsync(UserRole.Client, "cap-owner");
            var issuer = await CreateUserAsync(UserRole.Reseller, "cap-issuer");

            var m3uTsPlan = await CreatePlanAsync("M3U TS plan", supportsM3u: true, supportsEnigma2: false, outputHls: false);
            var magOnlyPlan = await CreatePlanAsync("MAG only plan", supportsM3u: false, supportsEnigma2: false, outputHls: true);

            var withPlan = await SeedSubscriptionAsync(
                owner,
                issuer,
                tariffPlanId: m3uTsPlan,
                storedFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);
            var planless = await SeedSubscriptionAsync(
                owner,
                issuer,
                tariffPlanId: null,
                storedFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);
            var magOnly = await SeedSubscriptionAsync(
                owner,
                issuer,
                tariffPlanId: magOnlyPlan,
                storedFormats: SubscriptionOutputFormat.Hls);

            using var response = await Client.GetAsync(
                "/admin/subscriptions?pageSize=100&sortBy=createdAt&sortOrder=asc",
                ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var rows = body.RootElement.GetProperty("items").EnumerateArray()
                .ToDictionary(row => Guid.Parse(row.GetProperty("id").GetString()!));

            var planRow = rows[withPlan];
            Assert.Equal(["mpegTs"], Names(planRow.GetProperty("outputFormats")));
            Assert.True(planRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.False(planRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.True(planRow.GetProperty("supportsMag").GetBoolean());

            var planlessRow = rows[planless];
            Assert.Equal(["mpegTs", "hls"], Names(planlessRow.GetProperty("outputFormats")));
            Assert.True(planlessRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.True(planlessRow.GetProperty("supportsEnigma2").GetBoolean());

            var magOnlyRow = rows[magOnly];
            Assert.Equal(["mpegTs", "hls"], Names(magOnlyRow.GetProperty("outputFormats")));
            Assert.False(magOnlyRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.False(magOnlyRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.True(magOnlyRow.GetProperty("supportsMag").GetBoolean());
        }

        [Fact]
        public async Task ResellerListProjectsEffectiveOutputFormatsForItsOwnRows()
        {
            var ct = TestContext.Current.CancellationToken;
            var seller = await CreateUserAsync(UserRole.Reseller, "cap-seller");
            await SignInAsync(UserRole.Reseller, "cap-seller", "Password1");

            var plan = await CreatePlanAsync("Reseller M3U plan", supportsM3u: true, supportsEnigma2: false, outputHls: false);
            var withPlan = await SeedSubscriptionAsync(
                seller,
                seller,
                tariffPlanId: plan,
                storedFormats: SubscriptionOutputFormat.Hls);
            var planless = await SeedSubscriptionAsync(
                seller,
                seller,
                tariffPlanId: null,
                storedFormats: SubscriptionOutputFormat.Hls);

            using var response = await Client.GetAsync("/reseller/subscriptions?pageSize=100", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var rows = body.RootElement.GetProperty("items").EnumerateArray()
                .ToDictionary(row => Guid.Parse(row.GetProperty("id").GetString()!));

            Assert.Equal(["mpegTs"], Names(rows[withPlan].GetProperty("outputFormats")));
            Assert.Equal(["hls"], Names(rows[planless].GetProperty("outputFormats")));
        }

        [Fact]
        public async Task ClientListProjectsAdditiveCapabilityFieldsAndEffectiveOutputFormats()
        {
            var ct = TestContext.Current.CancellationToken;
            var viewer = await CreateUserAsync(UserRole.Client, "cap-viewer");
            var issuer = await CreateUserAsync(UserRole.Reseller, "cap-viewer-issuer");
            await SignInAsync(UserRole.Client, "cap-viewer", "Password1");

            var m3uTsPlan = await CreatePlanAsync("Client M3U plan", supportsM3u: true, supportsEnigma2: false, outputHls: false);
            var magOnlyPlan = await CreatePlanAsync("Client MAG plan", supportsM3u: false, supportsEnigma2: false, outputHls: true);

            var withPlan = await SeedSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: m3uTsPlan,
                storedFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);
            var planless = await SeedSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: null,
                storedFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "AA:BB:CC:DD:EE:31");
            var magOnly = await SeedSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: magOnlyPlan,
                storedFormats: SubscriptionOutputFormat.MpegTs);

            using var response = await Client.GetAsync("/client/subscriptions?pageSize=100", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var rows = body.RootElement.GetProperty("items").EnumerateArray()
                .ToDictionary(row => Guid.Parse(row.GetProperty("id").GetString()!));

            var planRow = rows[withPlan];
            Assert.True(planRow.GetProperty("hasPlan").GetBoolean());
            Assert.True(planRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.True(planRow.GetProperty("supportsMag").GetBoolean());
            Assert.False(planRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.Equal(["mpegTs"], Names(planRow.GetProperty("outputFormats")));

            var planlessRow = rows[planless];
            Assert.False(planlessRow.GetProperty("hasPlan").GetBoolean());
            Assert.True(planlessRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.True(planlessRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.True(planlessRow.GetProperty("supportsMag").GetBoolean());
            Assert.Equal(["mpegTs"], Names(planlessRow.GetProperty("outputFormats")));

            var magOnlyRow = rows[magOnly];
            Assert.True(magOnlyRow.GetProperty("hasPlan").GetBoolean());
            Assert.False(magOnlyRow.GetProperty("supportsPlaylist").GetBoolean());
            Assert.True(magOnlyRow.GetProperty("supportsMag").GetBoolean());
            Assert.False(magOnlyRow.GetProperty("supportsEnigma2").GetBoolean());
            Assert.Equal(["mpegTs", "hls"], Names(magOnlyRow.GetProperty("outputFormats")));
        }

        private async Task<Guid> CreatePlanAsync(
            string name,
            bool supportsM3u,
            bool supportsEnigma2,
            bool outputHls)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var plans = scope.ServiceProvider.GetRequiredService<ITariffPlanRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await plans.AddAsync(
                new NewTariffPlan
                {
                    Name = name,
                    IsTrial = false,
                    Cost = 0,
                    DurationValue = 1,
                    DurationUnit = TariffPlanDurationUnit.Months,
                    SupportsM3u = supportsM3u,
                    SupportsMag = true,
                    SupportsEnigma2 = supportsEnigma2,
                    OutputMpegTs = true,
                    OutputHls = outputHls,
                    StrictStbDeviceId = false,
                    AllowRestream = false,
                    MaxConnections = 2,
                    AllowMultipleCountries = true
                },
                [BaseUserGroups.Clients],
                [],
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        private async Task<Guid> SeedSubscriptionAsync(
            Guid ownerId,
            Guid issuerId,
            Guid? tariffPlanId,
            SubscriptionOutputFormat storedFormats,
            string? enigma2Mac = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                issuerId,
                ct,
                outputFormats: storedFormats,
                tariffPlanId: tariffPlanId,
                enigma2Mac: enigma2Mac);
        }

        private static string[] Names(JsonElement array)
            => array.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray();
    }
}
