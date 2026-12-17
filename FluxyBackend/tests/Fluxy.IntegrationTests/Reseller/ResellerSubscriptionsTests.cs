using System.Net;
using System.Text.Json;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Reseller
{
    /// <summary>
    /// The reseller subscriptions surface: a role-only set of routes over the caller's own rows,
    /// narrowed per row, with a mandatory plan and an atomic credit spend.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The subject is the token and the rows are the caller's own.</b> Every test signs in as a
    /// reseller through <c>/auth/reseller-login</c> and every route answers about that account;
    /// the tests that plant another reseller's rows prove they never appear, and that a foreign id
    /// answers the same <c>subscription_not_found</c> as a random one.
    /// </para>
    /// <para>
    /// <b>Credits are proved through the balance and the ledger.</b> The one write path that moves
    /// them is the create and the prolong, so the tests read the balance back through
    /// <c>/auth/profile</c> and the ledger through <c>/reseller/credit-logs</c>, and prove that a
    /// failed insert rolls the decrement back with the same SQL trigger the admin credit suite
    /// uses.
    /// </para>
    /// </remarks>
    public sealed class ResellerSubscriptionsTests : IntegrationTestBase
    {
        public ResellerSubscriptionsTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        /// <summary>A counter that keeps every plan name, bouquet name and playlist id unique.</summary>
        private static int _sequence;

        [Fact]
        public async Task AResellerCreatesForItselfUnderAPlanAndThePlanOwnsTheRow()
        {
            var reseller = await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100, supportsMag: false, maxConnections: 3);

            using var created = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist(),

                // Plan-owned fields sent and none of them stored: the handler ignores what the
                // contract does not declare, and the plan derives the row.
                expireAt = "2030-01-01",
                maxConnections = 99,
                outputFormats = new[] { "hls" },
                isTrial = true,
                isRestreamer = true,
                isStbLock = true,
                isIspLock = true,
                magMac = "AA:BB:CC:DD:EE:01"
            });

            await AssertCodeAsync(created, HttpStatusCode.Created, "subscription_created");
            var id = IdFromLocation(created);

            using var detail = await GetAsync($"/reseller/subscriptions/{id}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

            using var body = await ReadJsonAsync(detail);
            var row = body.RootElement;

            Assert.Equal(reseller.ToString(), row.GetProperty("userId").GetString());
            Assert.Equal(planId, row.GetProperty("tariffPlanId").GetString());
            Assert.Equal(3, row.GetProperty("maxConnections").GetInt32());
            Assert.Equal(["mpegTs", "hls"], Names(row.GetProperty("outputFormats")));

            // The MAG is cleared because the plan does not deliver it, and the plan's trial and
            // restream flags are stored whatever the body said.
            Assert.Equal(JsonValueKind.Null, row.GetProperty("magMac").ValueKind);
            Assert.False(row.GetProperty("isTrial").GetBoolean());
            Assert.False(row.GetProperty("isRestreamer").GetBoolean());

            // The expiry is the plan's month from creation, not the body's 2030.
            Assert.True(
                row.GetProperty("expireAt").GetDateTimeOffset()
                    < new DateTimeOffset(2027, 12, 31, 0, 0, 0, TimeSpan.Zero));

            await AssertBalanceAsync(400);
        }

        [Fact]
        public async Task SelfAndAClientResolveWhileAnAdministratorAndAnotherResellerAreNotFound()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var client = await CreateUserAsync(UserRole.Client, "buyer");
            await CreateUserAsync(UserRole.Admin, "operator");
            await CreateUserAsync(UserRole.Reseller, "rival");

            using (var self = await GetAsync("/reseller/subscriptions/owners/lookup?username=seller"))
            {
                Assert.Equal(HttpStatusCode.OK, self.StatusCode);
                using var body = await ReadJsonAsync(self);
                Assert.True(body.RootElement.GetProperty("found").GetBoolean());
            }

            using (var buyer = await GetAsync("/reseller/subscriptions/owners/lookup?username=buyer"))
            {
                Assert.Equal(HttpStatusCode.OK, buyer.StatusCode);
                using var body = await ReadJsonAsync(buyer);
                Assert.True(body.RootElement.GetProperty("found").GetBoolean());
                Assert.Equal(client.ToString(), body.RootElement.GetProperty("userId").GetString());
            }

            foreach (var name in new[] { "operator", "rival", "nobody" })
            {
                using var response = await GetAsync($"/reseller/subscriptions/owners/lookup?username={name}");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                using var body = await ReadJsonAsync(response);
                Assert.False(body.RootElement.GetProperty("found").GetBoolean());
                Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("userId").ValueKind);
                Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("username").ValueKind);
                Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("role").ValueKind);
            }
        }

        [Fact]
        public async Task AMissingPlanIsRefusedAndNothingIsWritten()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);

            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = (string?)null,
                playlistId = Playlist()
            });

            await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

            using var body = await ReadJsonAsync(response);
            Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("tariffPlanId", out _));

            await AssertBalanceAsync(500);
        }

        [Fact]
        public async Task APlanOutsideTheOwnersGroupIsRefusedAndNothingIsCharged()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);

            var foreignGroup = await CreateGroupAsync("Foreign", UserRole.Client);
            var planId = await CreatePlanAsync(
                cost: 100,
                userGroupIds: [foreignGroup.ToString()]);

            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist()
            });

            await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

            using var body = await ReadJsonAsync(response);
            Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("tariffPlanId", out _));

            await AssertBalanceAsync(500);
        }

        [Fact]
        public async Task AnInsufficientBalanceIsItsOwnCodeAndWritesNothing()
        {
            await CreateAndSignInResellerAsync("seller", credits: 50);
            var planId = await CreatePlanAsync(cost: 100);

            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist()
            });

            await AssertCodeAsync(response, HttpStatusCode.PaymentRequired, "insufficient_credits");

            await AssertBalanceAsync(50);
            await AssertLedgerCountAsync(0);

            using var list = await GetAsync("/reseller/subscriptions");
            using var body = await ReadJsonAsync(list);
            Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task AZeroCostPlanChargesNothingAndWritesNoLedgerRow()
        {
            await CreateAndSignInResellerAsync("seller", credits: 50);
            var planId = await CreatePlanAsync(cost: 0);

            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist()
            });

            await AssertCodeAsync(response, HttpStatusCode.Created, "subscription_created");

            await AssertBalanceAsync(50);
            await AssertLedgerCountAsync(0);
        }

        [Fact]
        public async Task AChargedCreateMovesTheBalanceAndWritesOneLedgerLine()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 120);

            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist()
            });
            await AssertCodeAsync(response, HttpStatusCode.Created, "subscription_created");

            await AssertBalanceAsync(380);

            using var ledger = await GetAsync("/reseller/credit-logs");
            using var body = await ReadJsonAsync(ledger);
            var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());

            Assert.Equal(-120, row.GetProperty("amount").GetInt32());

            // The row names no issuing administrator: a reseller-spent row carries null.
            await using var connection = await Fixture.OpenConnectionAsync();
            Assert.Null(await ReadCreditLogIssuerAsync(
                connection,
                TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task AFailedInsertRollsTheDecrementBack()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 120);

            await using var connection = await Fixture.OpenConnectionAsync();
            const string trigger = "trg_reseller_credit_forced_failure";

            try
            {
                // The ledger insert is the failure after the decrement; the create cannot commit
                // the balance without it.
                await TestDataSeeder.InstallCreditLogFailureTriggerAsync(
                    connection,
                    trigger,
                    TestContext.Current.CancellationToken);

                using var response = await PostSubscriptionAsync(new
                {
                    ownerUsername = "seller",
                    tariffPlanId = planId,
                    playlistId = Playlist()
                });

                await AssertCodeAsync(response, HttpStatusCode.InternalServerError, "server_error");
            }
            finally
            {
                await TestDataSeeder.DropCreditLogFailureTriggerAsync(
                    connection,
                    trigger,
                    TestContext.Current.CancellationToken);
            }

            // The balance is unchanged and no subscription was written.
            await AssertBalanceAsync(500);

            using var list = await GetAsync("/reseller/subscriptions");
            using var body = await ReadJsonAsync(list);
            Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task AProlongExtendsAnActiveRowFromItsEndAndCharges()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);

            var id = await CreateSubscriptionAsync(planId);
            await AssertBalanceAsync(400);

            using var response = await PostJsonAsync(
                $"/reseller/subscriptions/{id}/prolong",
                new { },
                await GetCsrfTokenAsync());
            await AssertCodeAsync(response, HttpStatusCode.OK, "subscription_prolonged");

            // The create and the prolong are two charges.
            await AssertBalanceAsync(300);

            using var ledger = await GetAsync("/reseller/credit-logs");
            using var body = await ReadJsonAsync(ledger);
            Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task AProlongOfAnExpiredRowRevivesItFromNow()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);

            var id = await CreateSubscriptionAsync(planId);

            // Move the stored expiry into the past through the documented fixture: the create path
            // derives the expiry from the plan, so an expired row cannot be produced through it.
            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await SetExpireAtAsync(
                    connection,
                    id,
                    DateTimeOffset.UtcNow.AddMonths(-2),
                    TestContext.Current.CancellationToken);
            }

            using var response = await PostJsonAsync(
                $"/reseller/subscriptions/{id}/prolong",
                new { },
                await GetCsrfTokenAsync());
            await AssertCodeAsync(response, HttpStatusCode.OK, "subscription_prolonged");

            using var detail = await GetAsync($"/reseller/subscriptions/{id}");
            using var body = await ReadJsonAsync(detail);
            var expiry = body.RootElement.GetProperty("expireAt").GetDateTimeOffset();

            Assert.True(expiry > DateTimeOffset.UtcNow.AddDays(27));
            Assert.True(expiry < DateTimeOffset.UtcNow.AddDays(32));
        }

        [Fact]
        public async Task AForeignRowAnswersNotFoundOnEveryVerb()
        {
            var other = await CreateUserAsync(UserRole.Reseller, "rival", credits: 100);
            var foreignOwner = await CreateUserAsync(UserRole.Client, "visitor");
            var foreignSubscription = await PlantSubscriptionAsync(other, foreignOwner);

            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);
            var ownId = await CreateSubscriptionAsync(planId);

            foreach (var id in new[] { foreignSubscription, Guid.NewGuid() })
            {
                using (var detail = await GetAsync($"/reseller/subscriptions/{id}"))
                {
                    await AssertCodeAsync(detail, HttpStatusCode.NotFound, "subscription_not_found");
                }

                var csrf = await GetCsrfTokenAsync();

                using (var patch = await PatchJsonAsync(
                    $"/reseller/subscriptions/{id}",
                    new { playlistId = Playlist() },
                    csrf))
                {
                    await AssertCodeAsync(patch, HttpStatusCode.NotFound, "subscription_not_found");
                }

                using (var prolong = await PostJsonAsync(
                    $"/reseller/subscriptions/{id}/prolong",
                    new { },
                    csrf))
                {
                    await AssertCodeAsync(prolong, HttpStatusCode.NotFound, "subscription_not_found");
                }
            }

            // The own row is still reachable; the foreign one is not.
            using var own = await GetAsync($"/reseller/subscriptions/{ownId}");
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        [Fact]
        public async Task APlanFieldSentOnPatchIsRefusedByNameAndAnOwnerChangeIsRefused()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);
            var id = await CreateSubscriptionAsync(planId);

            using (var response = await PatchJsonAsync(
                $"/reseller/subscriptions/{id}",
                new { tariffPlanId = planId, expireAt = "2030-01-01" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

                using var body = await ReadJsonAsync(response);
                var errors = body.RootElement.GetProperty("errors");
                Assert.True(errors.TryGetProperty("tariffPlanId", out _));
                Assert.True(errors.TryGetProperty("expireAt", out _));
            }

            using (var response = await PatchJsonAsync(
                $"/reseller/subscriptions/{id}",
                new { ownerUsername = "someone-else" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

                using var body = await ReadJsonAsync(response);
                Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("ownerUsername", out _));
            }
        }

        [Fact]
        public async Task APatchWritesOnlyTheAllowedFields()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);
            var id = await CreateSubscriptionAsync(planId);

            var newPlaylist = Playlist();

            using var response = await PatchJsonAsync(
                $"/reseller/subscriptions/{id}",
                new
                {
                    playlistId = newPlaylist,
                    magMac = "AA:BB:CC:DD:EE:02",
                    ipWhitelist = new[] { "10.0.0.1" },
                    userAgentWhitelist = new[] { "Agent" }
                },
                await GetCsrfTokenAsync());

            await AssertCodeAsync(response, HttpStatusCode.OK, "subscription_updated");

            using var detail = await GetAsync($"/reseller/subscriptions/{id}");
            using var body = await ReadJsonAsync(detail);
            var row = body.RootElement;

            Assert.Equal(newPlaylist, row.GetProperty("playlistId").GetString());
            Assert.Equal("AA:BB:CC:DD:EE:02", row.GetProperty("magMac").GetString());
            Assert.Equal(["10.0.0.1"], Names(row.GetProperty("ipWhitelist")));
        }

        [Fact]
        public async Task ASecondResellerNeverSeesTheFirstsRowsAndTheOwnerFilterCannotWiden()
        {
            var seller = await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 0);

            await CreateSubscriptionAsync(planId);
            await CreateSubscriptionAsync(planId);

            // Beta's row is planted under another reseller and owner, so alpha's list must never
            // carry it and the owner filter can never widen to it.
            var beta = await CreateUserAsync(UserRole.Reseller, "beta", credits: 500);
            var betaOwner = await CreateUserAsync(UserRole.Client, "beta-viewer");
            var betaSubscription = await PlantSubscriptionAsync(beta, betaOwner);

            using var alphaList = await GetAsync("/reseller/subscriptions");
            using var alphaBody = await ReadJsonAsync(alphaList);
            Assert.Equal(2, alphaBody.RootElement.GetProperty("total").GetInt32());

            Assert.DoesNotContain(
                alphaBody.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("id").GetString() == betaSubscription.ToString());

            // An ownerId beta owns answers empty, because the filter cannot widen past the subject.
            using var filtered = await GetAsync($"/reseller/subscriptions?ownerId={beta}");
            using var filteredBody = await ReadJsonAsync(filtered);
            Assert.Equal(0, filteredBody.RootElement.GetProperty("total").GetInt32());

            // The owners list is the caller's distinct owners: the caller itself, deduplicated.
            using var owners = await GetAsync("/reseller/subscriptions/owners");
            using var ownersBody = await ReadJsonAsync(owners);
            var ownerRows = ownersBody.RootElement.EnumerateArray().ToArray();

            Assert.Single(ownerRows);
            Assert.Equal(seller.ToString(), ownerRows[0].GetProperty("id").GetString());
        }

        [Fact]
        public async Task ABulkAllowlistRefusesTheFourAdminActionsByName()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);

            foreach (var action in new[] { "delete", "change-tariff", "change-creator", "block-owner" })
            {
                using var response = await PostJsonAsync(
                    "/reseller/subscriptions/bulk",
                    new { action, ids = new[] { Guid.NewGuid().ToString() } },
                    await GetCsrfTokenAsync());

                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

                using var body = await ReadJsonAsync(response);
                Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("action", out _));
            }
        }

        [Fact]
        public async Task ABulkProlongChargesPerRowAndReportsAMixedSelection()
        {
            await CreateAndSignInResellerAsync("seller", credits: 350);
            var planId = await CreatePlanAsync(cost: 100);

            // Two owned rows (balance 150 after both) and one foreign row.
            var first = await CreateSubscriptionAsync(planId);
            var second = await CreateSubscriptionAsync(planId);

            var other = await CreateUserAsync(UserRole.Reseller, "rival", credits: 100);
            var foreignOwner = await CreateUserAsync(UserRole.Client, "visitor");
            var foreign = await PlantSubscriptionAsync(other, foreignOwner);

            // The first prolong pays (balance 50), the second cannot (100 > 50), the foreign id is
            // not the caller's. The run answers 200 with a per-row verdict for all three.
            using var response = await PostJsonAsync(
                "/reseller/subscriptions/bulk",
                new
                {
                    action = "prolong",
                    ids = new[] { first.ToString(), second.ToString(), foreign.ToString() }
                },
                await GetCsrfTokenAsync());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var items = body.RootElement.GetProperty("items").EnumerateArray().ToList();

            Assert.Equal(3, items.Count);

            var firstEntry = items.Single(item => item.GetProperty("id").GetString() == first.ToString());
            Assert.True(firstEntry.GetProperty("ok").GetBoolean());
            Assert.Equal(100, firstEntry.GetProperty("creditsCharged").GetInt32());

            var secondEntry = items.Single(item => item.GetProperty("id").GetString() == second.ToString());
            Assert.False(secondEntry.GetProperty("ok").GetBoolean());
            Assert.Equal("insufficient_credits", secondEntry.GetProperty("code").GetString());

            var foreignEntry = items.Single(item => item.GetProperty("id").GetString() == foreign.ToString());
            Assert.False(foreignEntry.GetProperty("ok").GetBoolean());
            Assert.Equal("subscription_not_found", foreignEntry.GetProperty("code").GetString());
        }

        [Fact]
        public async Task ABulkDeletePlaylistSucceedsOnAnAlreadyEmptyField()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 0);

            // A row with a MAG device as well as the playlist, so clearing the playlist leaves a
            // service and the minimum-one-service rule does not refuse it.
            var id = await CreateSubscriptionAsync(planId, magMac: "AA:BB:CC:DD:EE:09");

            // First clear lands.
            using (var first = await PostJsonAsync(
                "/reseller/subscriptions/bulk",
                new { action = "delete-playlist", ids = new[] { id } },
                await GetCsrfTokenAsync()))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            // The second clear is a no-op that still succeeds.
            using var response = await PostJsonAsync(
                "/reseller/subscriptions/bulk",
                new { action = "delete-playlist", ids = new[] { id } },
                await GetCsrfTokenAsync());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());

            Assert.True(item.GetProperty("ok").GetBoolean());
            Assert.Equal(0, item.GetProperty("creditsCharged").GetInt32());
        }

        [Fact]
        public async Task AResellerReadsOnlyTheSellablePlansWithCostAndAnUnresolvableOwnerIsNotFound()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);

            var sellable = await CreatePlanAsync(cost: 42, name: "Sellable");
            var foreignGroup = await CreateGroupAsync("Foreign", UserRole.Client);
            await CreatePlanAsync(
                cost: 900,
                name: "Foreign",
                userGroupIds: [foreignGroup.ToString()]);

            using (var response = await GetAsync("/reseller/tariff-plans"))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(response);
                var rows = body.RootElement.GetProperty("items").EnumerateArray().ToList();
                var ids = rows.Select(item => item.GetProperty("id").GetString()).ToArray();

                Assert.Contains(sellable, ids);

                var row = rows.Single(item => item.GetProperty("id").GetString() == sellable);
                Assert.Equal(42, row.GetProperty("cost").GetInt32());

                // The list carries the bouquet names, not only their count: the helper creates one
                // bouquet per plan, named "<plan name> bouquet <sequence>".
                var names = row.GetProperty("bouquetNames").EnumerateArray()
                    .Select(name => name.GetString())
                    .ToList();
                Assert.Single(names);
                Assert.StartsWith("Sellable bouquet ", names[0], StringComparison.Ordinal);
            }

            // The detail read carries the same names beside the identifiers, for the form's summary.
            using (var detail = await GetAsync($"/reseller/tariff-plans/{sellable}"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

                using var detailBody = await ReadJsonAsync(detail);
                var plan = detailBody.RootElement;
                var names = plan.GetProperty("bouquetNames").EnumerateArray()
                    .Select(name => name.GetString())
                    .ToList();

                Assert.Single(names);
                Assert.StartsWith("Sellable bouquet ", names[0], StringComparison.Ordinal);
                Assert.Single(plan.GetProperty("bouquetIds").EnumerateArray());
            }

            // An owner this reseller cannot resolve answers owner_not_found.
            var rival = await CreateUserAsync(UserRole.Reseller, "rival");
            using var refused = await GetAsync($"/reseller/tariff-plans?ownerId={rival}");
            await AssertCodeAsync(refused, HttpStatusCode.NotFound, "owner_not_found");
        }

        [Fact]
        public async Task TheConnectionLogIsScopedToTheCallersOwnSubscriptions()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 0);
            var ownSubscription = Guid.Parse(await CreateSubscriptionAsync(planId));

            var otherOwner = await CreateUserAsync(UserRole.Client, "foreign");
            var other = await CreateUserAsync(UserRole.Reseller, "rival", credits: 100);
            var foreignSubscription = await PlantSubscriptionAsync(other, otherOwner);

            var streamId = Guid.NewGuid();

            await using var connection = await Fixture.OpenConnectionAsync();

            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                ownSubscription,
                ConnectionStreamKind.VideoStream,
                streamId,
                DateTimeOffset.UtcNow.AddHours(-1),
                cancellationToken: TestContext.Current.CancellationToken);

            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                foreignSubscription,
                ConnectionStreamKind.VideoStream,
                streamId,
                DateTimeOffset.UtcNow.AddHours(-1),
                cancellationToken: TestContext.Current.CancellationToken);

            using var response = await GetAsync("/reseller/connection-logs");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());

            var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(ownSubscription.ToString(), row.GetProperty("subscriptionId").GetString());
        }

        [Fact]
        public async Task TheServerOptionsReadAnswersThePickerAndTheAdminOptionsStillRefuse()
        {
            await CreateAndSignInResellerAsync("seller");

            using (var options = await GetAsync("/reseller/servers/options"))
            {
                Assert.Equal(HttpStatusCode.OK, options.StatusCode);
                Assert.True(options.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(options);
                var rows = body.RootElement.EnumerateArray().ToList();

                // The main server row every installation has is one of them.
                Assert.NotEmpty(rows);
                Assert.All(rows, row =>
                {
                    Assert.True(Guid.TryParse(row.GetProperty("id").GetString(), out _));
                    Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("name").GetString()));
                });
            }

            using var admin = await GetAsync("/admin/servers/options");
            await AssertCodeAsync(admin, HttpStatusCode.Forbidden, "auth_role_changed");
        }

        [Fact]
        public async Task TwoParallelCreatesCannotOverdraw()
        {
            // The balance is exactly one plan's cost, so two parallel creates can only let one
            // through. The conditional decrement in the transaction is what decides it.
            await CreateAndSignInResellerAsync("seller", credits: 100);
            var planId = await CreatePlanAsync(cost: 100);

            // Both requests carry their own client so their cookie jars do not race on the shared
            // container; both sign in as the same account on separate sessions.
            using var a = Fixture.CreateClient();
            using var b = Fixture.CreateClient();
            await SignInAsync(UserRole.Reseller, "seller", "Password1", a);
            await SignInAsync(UserRole.Reseller, "seller", "Password1", b);

            var csrfA = await GetCsrfTokenAsync(a);
            var csrfB = await GetCsrfTokenAsync(b);

            var first = PostJsonAsync(
                "/reseller/subscriptions",
                new { ownerUsername = "seller", tariffPlanId = planId, playlistId = Playlist() },
                csrfA,
                a);
            var second = PostJsonAsync(
                "/reseller/subscriptions",
                new { ownerUsername = "seller", tariffPlanId = planId, playlistId = Playlist() },
                csrfB,
                b);

            using var firstResponse = await first;
            using var secondResponse = await second;

            var statuses = new[] { firstResponse.StatusCode, secondResponse.StatusCode }
                .OrderBy(code => code)
                .ToArray();

            // Exactly one create lands and the other is refused for the balance.
            Assert.Equal(HttpStatusCode.Created, statuses[0]);
            Assert.Equal(HttpStatusCode.PaymentRequired, statuses[1]);

            await AssertBalanceAsync(0);

            using var list = await GetAsync("/reseller/subscriptions");
            using var body = await ReadJsonAsync(list);
            Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task TwoParallelProlongsCannotDoubleCharge()
        {
            // Both prolongations can pay, so the transaction's conditional decrement lets both
            // through. What the row lock inside the transaction decides is that each charge buys
            // the extension it paid for: the second reads the expiry the first committed instead
            // of the one both would have read before the transaction.
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);

            var id = await CreateSubscriptionAsync(planId);
            await AssertBalanceAsync(400);

            var before = await ReadExpiryAsync(id);

            // Both requests carry their own client so their cookie jars do not race on the shared
            // container; both sign in as the same account on separate sessions.
            using var a = Fixture.CreateClient();
            using var b = Fixture.CreateClient();
            await SignInAsync(UserRole.Reseller, "seller", "Password1", a);
            await SignInAsync(UserRole.Reseller, "seller", "Password1", b);

            var csrfA = await GetCsrfTokenAsync(a);
            var csrfB = await GetCsrfTokenAsync(b);

            var first = PostJsonAsync(
                $"/reseller/subscriptions/{id}/prolong",
                new { },
                csrfA,
                a);
            var second = PostJsonAsync(
                $"/reseller/subscriptions/{id}/prolong",
                new { },
                csrfB,
                b);

            using var firstResponse = await first;
            using var secondResponse = await second;

            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);

            // Two successful prolongations are two extensions: the plan's month on top of the
            // create's month, twice.
            // The expectation is `AddMonths(1)` twice, not `AddMonths(2)`: each prolongation
            // applies its own calendar month to the expiry it reads, and `AddMonths` clamps
            // month-ends, so a base on a 29th-31st can compose to a different day than a single
            // two-month step (e.g. Jan 31 + 1 + 1 = Mar 28, but Jan 31 + 2 = Mar 31). Do not
            // "simplify" this back to `AddMonths(2)`.
            Assert.Equal(before.AddMonths(1).AddMonths(1), await ReadExpiryAsync(id));

            // And exactly two plan prices left the balance, so no charge bought nothing.
            await AssertBalanceAsync(200);
        }

        [Fact]
        public async Task AnAdministratorOrAnotherResellerCannotBeAnOwnerOnCreate()
        {
            await CreateAndSignInResellerAsync("seller", credits: 500);
            var planId = await CreatePlanAsync(cost: 100);

            await CreateUserAsync(UserRole.Admin, "operator");
            await CreateUserAsync(UserRole.Reseller, "rival");

            // The lookup endpoint already answers both as not found; this proves the create path
            // refuses them by the owner field, writes nothing and charges nothing.
            foreach (var ownerUsername in new[] { "operator", "rival" })
            {
                using var response = await PostSubscriptionAsync(new
                {
                    ownerUsername,
                    tariffPlanId = planId,
                    playlistId = Playlist()
                });

                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");

                using var body = await ReadJsonAsync(response);
                Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("ownerUsername", out _));

                using var list = await GetAsync("/reseller/subscriptions");
                using var page = await ReadJsonAsync(list);
                Assert.Equal(0, page.RootElement.GetProperty("total").GetInt32());

                await AssertBalanceAsync(500);
            }
        }

        [Fact]
        public async Task TheReadOnlySurfacesAnswerMethodNotAllowedToEveryWrite()
        {
            await CreateAndSignInResellerAsync("seller");
            var csrf = await GetCsrfTokenAsync();

            foreach (var path in new[] { "/reseller/tariff-plans", "/reseller/connection-logs" })
            {
                using (var post = await PostJsonAsync(path, new { }, csrf))
                {
                    await AssertCodeAsync(post, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var put = await PutJsonAsync(path, new { }, csrf))
                {
                    await AssertCodeAsync(put, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var patch = await PatchJsonAsync(path, new { }, csrf))
                {
                    await AssertCodeAsync(patch, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var delete = await DeleteAsync(path, csrf))
                {
                    await AssertCodeAsync(delete, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }
            }
        }

        [Fact]
        public async Task ThePlaylistGeneratorMintsAnUnusedIdAndRequiresCsrf()
        {
            await CreateAndSignInResellerAsync("seller");

            using (var unsigned = await PostJsonAsync("/reseller/subscriptions/playlist-id", new { }))
            {
                await AssertCodeAsync(unsigned, HttpStatusCode.BadRequest, "csrf_invalid");
            }

            using var response = await PostJsonAsync(
                "/reseller/subscriptions/playlist-id",
                new { },
                await GetCsrfTokenAsync());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var id = body.RootElement.GetProperty("playlistId").GetString();

            Assert.NotNull(id);
            Assert.Equal(32, id!.Length);
        }

        [Fact]
        public async Task EveryAdminSurfaceStillRefusesAReseller()
        {
            await CreateAndSignInResellerAsync("seller");

            foreach (var path in new[]
            {
                "/admin/subscriptions",
                "/admin/tariff-plans",
                "/admin/connection-logs",
                "/admin/servers/options"
            })
            {
                using var response = await GetAsync(path);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        // ---- helpers -------------------------------------------------------

        /// <summary>Creates a reseller in the base group, with a balance, and signs it in.</summary>
        private async Task<Guid> CreateAndSignInResellerAsync(string username, int credits = 0)
        {
            var id = await CreateUserAsync(UserRole.Reseller, username, credits: credits);
            await SignInAsync(UserRole.Reseller, username, "Password1");

            return id;
        }

        /// <summary>Creates a plan available to the reseller base group, with the price asked.</summary>
        /// <remarks>
        /// Plans are created by an administrator, so this helper signs in an operator on its own
        /// client rather than switching the reseller's session. Each call uses a fresh operator so
        /// two plans in one test do not collide on the base group's membership.
        /// </remarks>
        private async Task<string> CreatePlanAsync(
            int cost,
            string? name = null,
            bool supportsMag = true,
            int maxConnections = 2,
            IReadOnlyList<string>? userGroupIds = null)
        {
            var sequence = ++_sequence;

            using var admin = Fixture.CreateClient();
            await CreateUserAsync(UserRole.Admin, $"plan-operator-{sequence}");
            await SignInAsync(UserRole.Admin, $"plan-operator-{sequence}", "Password1", admin);

            var planName = name ?? $"Plan {sequence}";

            using var bouquet = await PostJsonAsync(
                "/admin/bouquets",
                new { name = $"{planName} bouquet {sequence}" },
                await GetCsrfTokenAsync(admin),
                admin);
            await AssertCodeAsync(bouquet, HttpStatusCode.Created, "bouquet_created");
            var bouquetId = IdFromLocation(bouquet);

            using var response = await PostJsonAsync(
                "/admin/tariff-plans",
                new
                {
                    name = planName,
                    isTrial = false,
                    cost,
                    durationValue = 1,
                    durationUnit = "months",
                    supportsM3u = true,
                    supportsMag,
                    supportsEnigma2 = true,
                    outputMpegTs = true,
                    outputHls = true,
                    strictStbDeviceId = false,
                    allowRestream = false,
                    maxConnections,
                    allowMultipleCountries = true,
                    userGroupIds = userGroupIds ?? [BaseUserGroups.Resellers.ToString()],
                    bouquetIds = new[] { bouquetId }
                },
                await GetCsrfTokenAsync(admin),
                admin);

            await AssertCodeAsync(response, HttpStatusCode.Created, "tariff_plan_created");
            return IdFromLocation(response);
        }

        /// <summary>Issues a subscription for the signed-in reseller to itself.</summary>
        private async Task<string> CreateSubscriptionAsync(string planId, string? magMac = null)
        {
            using var response = await PostSubscriptionAsync(new
            {
                ownerUsername = "seller",
                tariffPlanId = planId,
                playlistId = Playlist(),
                magMac
            });

            await AssertCodeAsync(response, HttpStatusCode.Created, "subscription_created");
            return IdFromLocation(response);
        }

        /// <summary>Plants a subscription for an arbitrary reseller and owner, for foreign-row tests.</summary>
        private async Task<Guid> PlantSubscriptionAsync(Guid resellerId, Guid ownerId)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                resellerId,
                cancellationToken: TestContext.Current.CancellationToken);
        }

        /// <summary>Moves a subscription's stored expiry into the past through the SQL fixture.</summary>
        private static async Task SetExpireAtAsync(
            NpgsqlConnection connection,
            string subscriptionId,
            DateTimeOffset expireAt,
            CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                "update subscriptions set expire_at = @expire_at where id = @id",
                connection);

            command.Parameters.AddWithValue("expire_at", expireAt);
            command.Parameters.AddWithValue("id", Guid.Parse(subscriptionId));

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task<HttpResponseMessage> PostSubscriptionAsync(object body)
            => await PostJsonAsync("/reseller/subscriptions", body, await GetCsrfTokenAsync());

        private Task<HttpResponseMessage> GetAsync(string path)
            => Client.GetAsync(path, TestContext.Current.CancellationToken);

        /// <summary>Reads one subscription's stored expiry through the detail route.</summary>
        private async Task<DateTimeOffset> ReadExpiryAsync(string id)
        {
            using var response = await GetAsync($"/reseller/subscriptions/{id}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            return body.RootElement.GetProperty("expireAt").GetDateTimeOffset();
        }

        private async Task AssertBalanceAsync(int expected)
        {
            using var response = await GetAsync("/auth/profile");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            Assert.Equal(expected, body.RootElement.GetProperty("credits").GetInt32());
        }

        private async Task AssertLedgerCountAsync(int expected)
        {
            using var response = await GetAsync("/reseller/credit-logs");
            using var body = await ReadJsonAsync(response);
            Assert.Equal(expected, body.RootElement.GetProperty("total").GetInt32());
        }

        private static string[] Names(JsonElement items)
            => items.EnumerateArray().Select(item => item.GetString()!).ToArray();

        /// <summary>A 32-hex playlist id, unique per call so a test can issue several rows.</summary>
        private static string Playlist() => Guid.NewGuid().ToString("N");

        /// <summary>Reads the issuer of the only credit log row, or null; a reseller row's is null.</summary>
        private static async Task<Guid?> ReadCreditLogIssuerAsync(
            NpgsqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                "select issued_by_id from credit_logs order by created_at desc limit 1",
                connection);

            var value = await command.ExecuteScalarAsync(cancellationToken);

            return value is DBNull or null ? null : (Guid)value;
        }
    }
}
