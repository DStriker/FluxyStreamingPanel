using System.Net;
using System.Text.Json;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Npgsql;

namespace Fluxy.IntegrationTests.Reseller
{
    /// <summary>
    /// The two reseller log reads: the credit ledger and the audit log, both scoped to the subject
    /// of the presented token.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The subject is the token's account and nothing else.</b> Every test signs in as a
    /// reseller through <c>/auth/reseller-login</c> and reads <c>GET /reseller/credit-logs</c> or
    /// <c>GET /reseller/user-logs</c>; no test passes an identifier that is supposed to select the
    /// scope, because the endpoints have no identifier to pass. The tests that send
    /// <c>resellerId</c>, <c>userIds</c>, <c>groupIds</c> and the network filters exist to prove
    /// they are ignored, never honoured.
    /// </para>
    /// <para>
    /// <b>Rows are planted at chosen instants through the documented SQL fixtures.</b> Neither log
    /// has a reseller-side write path, and the production audit clock is frozen for the run, so a
    /// test that needs a range boundary, an inverted range or three rows in one instant plants
    /// them through <see cref="TestDataSeeder"/> - the same split the admin log suites use.
    /// </para>
    /// <para>
    /// <b>Signing in writes an audit row of its own.</b> A successful reseller sign-in is a login
    /// event, so the user-log assertions always account for that row rather than assuming a
    /// pristine table; the credit table has no such side effect.
    /// </para>
    /// </remarks>
    public sealed class ResellerLogsTests : IntegrationTestBase
    {
        /// <summary>The two collections of this feature, both read-only.</summary>
        private static readonly string[] Paths =
        [
            "/reseller/credit-logs",
            "/reseller/user-logs"
        ];

        public ResellerLogsTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AResellerReadsBothCollectionsWithNoStoreAndAPageEnvelope()
        {
            await CreateAndSignInResellerAsync("reseller");

            using (var credit = await GetAsync("/reseller/credit-logs"))
            {
                Assert.Equal(HttpStatusCode.OK, credit.StatusCode);
                Assert.True(credit.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(credit);
                var root = body.RootElement;

                Assert.Equal(JsonValueKind.Array, root.GetProperty("items").ValueKind);
                Assert.Equal(0, root.GetProperty("items").GetArrayLength());
                Assert.Equal(0, root.GetProperty("total").GetInt32());
                Assert.Equal(1, root.GetProperty("page").GetInt32());
                Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
            }

            using (var users = await GetAsync("/reseller/user-logs"))
            {
                Assert.Equal(HttpStatusCode.OK, users.StatusCode);
                Assert.True(users.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(users);
                var root = body.RootElement;

                Assert.Equal(JsonValueKind.Array, root.GetProperty("items").ValueKind);
                Assert.Equal(1, root.GetProperty("total").GetInt32());
                Assert.Equal(1, root.GetProperty("page").GetInt32());
                Assert.Equal(20, root.GetProperty("pageSize").GetInt32());

                // The sign-in that opened this session is the one row, and it is a login.
                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                Assert.Equal("login", row.GetProperty("recordType").GetString());
            }
        }

        [Fact]
        public async Task AClientIsRefusedByTheRoleGateOnBothCollections()
        {
            await CreateUserAsync(UserRole.Client, "visitor");
            await SignInAsync(UserRole.Client, "visitor", "Password1");

            foreach (var path in Paths)
            {
                using var response = await GetAsync(path);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task AnAdminIsRefusedByTheResellerRoleOnBothCollections()
        {
            await CreateAdminAndSignInAsync();

            foreach (var path in Paths)
            {
                using var response = await GetAsync(path);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task AnAnonymousCallerIsSentToSignInOnBothCollections()
        {
            using var anonymous = Fixture.CreateClient();

            foreach (var path in Paths)
            {
                using var response = await anonymous.GetAsync(
                    path,
                    TestContext.Current.CancellationToken);

                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }
        }

        [Fact]
        public async Task TwoResellersSeeOnlyTheirOwnRowsAndTheAdminQueryFiltersAreIgnored()
        {
            // The accounts exist before the rows, because a credit line names its reseller and an
            // audit line names its account.
            var alpha = await CreateUserAsync(UserRole.Reseller, "alpha-one");
            var beta = await CreateUserAsync(UserRole.Reseller, "beta-one");

            await using var connection = await Fixture.OpenConnectionAsync();

            var alphaCredits = new[]
            {
                await PlantCreditAsync(connection, alpha, 10, "Alpha issued 10", At(1, 1)),
                await PlantCreditAsync(connection, alpha, -4, "Alpha spent 4", At(1, 2))
            };
            var betaCredits = new[]
            {
                await PlantCreditAsync(connection, beta, 99, "Beta issued 99", At(1, 3))
            };

            var alphaEvents = new[]
            {
                await PlantUserLogAsync(connection, alpha, UserLogRecordType.Login, At(1, 4), "Alpha signed in."),
                await PlantUserLogAsync(
                    connection, alpha, UserLogRecordType.PasswordChange, At(1, 5), "Alpha changed its password.")
            };
            var betaEvents = new[]
            {
                await PlantUserLogAsync(connection, beta, UserLogRecordType.Login, At(1, 6), "Beta signed in.")
            };

            await SignInAsync(UserRole.Reseller, "alpha-one", "Password1");

            using var betaClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Reseller, "beta-one", "Password1", betaClient);

            // Alpha's credit page holds exactly its own two rows.
            using (var credit = await GetAsync("/reseller/credit-logs"))
            {
                Assert.Equal(HttpStatusCode.OK, credit.StatusCode);

                using var body = await ReadJsonAsync(credit);
                var root = body.RootElement;
                Assert.Equal(2, root.GetProperty("total").GetInt32());
                Assert.Equal(
                    alphaCredits.OrderBy(id => id).ToArray(),
                    Ids(root.GetProperty("items")).OrderBy(id => id).ToArray());

                // The amount is the signed delta the row carries, and it is the integer the admin
                // credit contract already answers that same ledger row with - not a wider numeric
                // type a second screen would have to reconcile.
                var amounts = root.GetProperty("items").EnumerateArray()
                    .Select(row =>
                    {
                        var amount = row.GetProperty("amount");
                        Assert.Equal(JsonValueKind.Number, amount.ValueKind);

                        return amount.GetInt32();
                    })
                    .OrderBy(value => value)
                    .ToArray();

                Assert.Equal(new[] { -4, 10 }, amounts);
            }

            // Naming beta's identifier changes neither the rows nor the total: resellerId is not
            // a parameter of this action, so the page is still alpha's own two rows.
            using (var spoofed = await GetAsync(
                $"/reseller/credit-logs?resellerId={beta}&sortBy=amount&sortOrder=desc"))
            {
                Assert.Equal(HttpStatusCode.OK, spoofed.StatusCode);

                using var body = await ReadJsonAsync(spoofed);
                Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(
                    alphaCredits.OrderBy(id => id).ToArray(),
                    Ids(body.RootElement.GetProperty("items")).OrderBy(id => id).ToArray());
            }

            using (var betaCredit = await betaClient.GetAsync(
                "/reseller/credit-logs",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, betaCredit.StatusCode);

                using var body = await ReadJsonAsync(betaCredit);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(betaCredits, Ids(body.RootElement.GetProperty("items")));
            }

            // Alpha's audit page is its two planted events plus its own sign-in. Beta's row is
            // not in it.
            using (var users = await GetAsync("/reseller/user-logs"))
            {
                Assert.Equal(HttpStatusCode.OK, users.StatusCode);

                using var body = await ReadJsonAsync(users);
                var root = body.RootElement;
                var ids = Ids(root.GetProperty("items"));

                Assert.Equal(3, root.GetProperty("total").GetInt32());
                Assert.DoesNotContain(betaEvents[0], ids);
                Assert.All(alphaEvents, id => Assert.Contains(id, ids));
            }

            // The account, group and network filters are not parameters of this action either:
            // naming them cannot pull beta's row in or drop alpha's own.
            using (var spoofed = await GetAsync(
                $"/reseller/user-logs?userIds={beta}&groupIds={Guid.NewGuid()}&ip=198.51.100.7&country=FR&isp=Other"))
            {
                Assert.Equal(HttpStatusCode.OK, spoofed.StatusCode);

                using var body = await ReadJsonAsync(spoofed);
                var root = body.RootElement;
                var ids = Ids(root.GetProperty("items"));

                Assert.Equal(3, root.GetProperty("total").GetInt32());
                Assert.DoesNotContain(betaEvents[0], ids);
                Assert.DoesNotContain(
                    root.GetProperty("items").EnumerateArray(),
                    row => row.GetProperty("description").GetString() == "Beta signed in.");
            }

            // The other direction, so isolation is proven on the audit side too: beta sees its
            // planted event plus its own sign-in and none of alpha's events.
            using (var betaUsers = await betaClient.GetAsync(
                "/reseller/user-logs",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, betaUsers.StatusCode);

                using var body = await ReadJsonAsync(betaUsers);
                var root = body.RootElement;
                var ids = Ids(root.GetProperty("items"));

                Assert.Equal(2, root.GetProperty("total").GetInt32());
                Assert.Contains(betaEvents[0], ids);
                Assert.All(alphaEvents, id => Assert.DoesNotContain(id, ids));
            }
        }

        [Fact]
        public async Task ThePageBoundsAreRefusedRatherThanClampedOnBothCollections()
        {
            await CreateAndSignInResellerAsync("reseller");

            foreach (var path in Paths)
            {
                using (var overCeiling = await GetAsync($"{path}?pageSize=1001"))
                {
                    await AssertCodeAsync(overCeiling, HttpStatusCode.BadRequest, "validation_failed");

                    using var body = await ReadJsonAsync(overCeiling);
                    Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("pageSize", out _));
                }

                using (var zeroPage = await GetAsync($"{path}?page=0"))
                {
                    await AssertCodeAsync(zeroPage, HttpStatusCode.BadRequest, "validation_failed");

                    using var body = await ReadJsonAsync(zeroPage);
                    Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("page", out _));
                }

                // Neither resource orders by the admin surface's joined username, so that field
                // names nothing here either.
                using (var badSort = await GetAsync($"{path}?sortBy=username"))
                {
                    await AssertCodeAsync(badSort, HttpStatusCode.BadRequest, "validation_failed");

                    using var body = await ReadJsonAsync(badSort);
                    Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("sortBy", out _));
                }
            }
        }

        [Fact]
        public async Task TheTieBreakKeepsPagesDisjointUnderTheSubject()
        {
            var reseller = await CreateAndSignInResellerAsync("reseller");

            await using var connection = await Fixture.OpenConnectionAsync();

            // Three rows written in one instant: without the identifier tie-break a page turn
            // could show one twice and skip another.
            var wroteAt = At(4, 1);
            var ids = new[]
            {
                await PlantCreditAsync(connection, reseller, 1, "One", wroteAt),
                await PlantCreditAsync(connection, reseller, 2, "Two", wroteAt),
                await PlantCreditAsync(connection, reseller, 3, "Three", wroteAt)
            };

            var seen = new List<Guid>();

            for (var page = 1; page <= 3; page++)
            {
                using var response = await GetAsync(
                    $"/reseller/credit-logs?page={page}&pageSize=1&sortBy=createdAt&sortOrder=desc");

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                using var body = await ReadJsonAsync(response);
                Assert.Equal(3, body.RootElement.GetProperty("total").GetInt32());
                seen.AddRange(Ids(body.RootElement.GetProperty("items")));
            }

            Assert.Equal(3, seen.Distinct().Count());
            Assert.Equal(ids.OrderBy(id => id).ToArray(), seen.OrderBy(id => id).ToArray());

            // The tie-break direction is pinned literally: rows sharing an instant come out by
            // the canonical identifier text when the request asks for descending.
            using var tied = await GetAsync(
                "/reseller/credit-logs?sortBy=createdAt&sortOrder=desc");

            using var tiedBody = await ReadJsonAsync(tied);
            Assert.Equal(
                ids
                    .Select(id => id.ToString("D"))
                    .OrderByDescending(text => text, StringComparer.Ordinal)
                    .ToArray(),
                Ids(tiedBody.RootElement.GetProperty("items"))
                    .Select(id => id.ToString("D"))
                    .ToArray());
        }

        [Fact]
        public async Task TheDateBoundsAreInclusiveAndAnInvertedRangeIsEmpty()
        {
            var reseller = await CreateAndSignInResellerAsync("reseller");

            await using var connection = await Fixture.OpenConnectionAsync();

            var oldest = await PlantCreditAsync(connection, reseller, -1, "Oldest", At(1, 1));
            var boundary = await PlantCreditAsync(connection, reseller, -2, "Boundary", At(2, 1));
            await PlantCreditAsync(connection, reseller, -3, "Newest", At(3, 1));

            // Both ends inclusive: the bounds name the rows' own instants - noon on the first of
            // January and noon on the first of February, exactly where the fixture plants them.
            using (var bounded = await GetAsync(
                "/reseller/credit-logs?dateFrom=2026-01-01T12:00:00Z&dateTo=2026-02-01T12:00:00Z"))
            {
                Assert.Equal(HttpStatusCode.OK, bounded.StatusCode);

                using var body = await ReadJsonAsync(bounded);
                Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(
                    new[] { boundary, oldest }.OrderBy(id => id).ToArray(),
                    Ids(body.RootElement.GetProperty("items")).OrderBy(id => id).ToArray());
            }

            using (var inverted = await GetAsync(
                "/reseller/credit-logs?dateFrom=2026-02-01T12:00:00Z&dateTo=2026-01-01T12:00:00Z"))
            {
                Assert.Equal(HttpStatusCode.OK, inverted.StatusCode);

                using var body = await ReadJsonAsync(inverted);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
                Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
            }

            // The same inclusive bounds on the audit log. The upper bound sits just after the
            // second event, so the sign-in row written at the run's frozen clock stays out of
            // the count and only the two planted events fall inside it.
            var firstEvent = await PlantUserLogAsync(
                connection, reseller, UserLogRecordType.Login, At(1, 2), "First event.");
            var secondEvent = await PlantUserLogAsync(
                connection, reseller, UserLogRecordType.PasswordChange, At(2, 2), "Second event.");
            await PlantUserLogAsync(
                connection, reseller, UserLogRecordType.Logout, At(3, 2), "Third event.");

            using (var bounded = await GetAsync(
                "/reseller/user-logs?dateFrom=2026-01-01T12:00:00Z&dateTo=2026-02-02T12:00:00Z"))
            {
                Assert.Equal(HttpStatusCode.OK, bounded.StatusCode);

                using var body = await ReadJsonAsync(bounded);
                Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(
                    new[] { firstEvent, secondEvent }.OrderBy(id => id).ToArray(),
                    Ids(body.RootElement.GetProperty("items")).OrderBy(id => id).ToArray());
            }

            using (var inverted = await GetAsync(
                "/reseller/user-logs?dateFrom=2026-02-01T12:00:00Z&dateTo=2026-01-01T12:00:00Z"))
            {
                Assert.Equal(HttpStatusCode.OK, inverted.StatusCode);

                using var body = await ReadJsonAsync(inverted);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
                Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
            }
        }

        [Fact]
        public async Task TheRecordTypeFilterKeepsOnlyThatType()
        {
            var reseller = await CreateAndSignInResellerAsync("reseller");

            await using var connection = await Fixture.OpenConnectionAsync();

            var login = await PlantUserLogAsync(
                connection, reseller, UserLogRecordType.Login, At(5, 1), "Alpha signed in.");
            var changed = await PlantUserLogAsync(
                connection, reseller, UserLogRecordType.PasswordChange, At(5, 2), "Alpha changed its password.");

            using var response = await GetAsync("/reseller/user-logs?recordTypes=password_change");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;
            var rows = root.GetProperty("items").EnumerateArray().ToArray();

            Assert.Equal(1, root.GetProperty("total").GetInt32());
            Assert.Equal(changed, Guid.Parse(Assert.Single(rows).GetProperty("id").GetString()!));
            Assert.Equal("password_change", rows[0].GetProperty("recordType").GetString());
            Assert.DoesNotContain(rows, row => row.GetProperty("id").GetString() == login.ToString());

            // A name outside the vocabulary is refused under its own parameter, not widened.
            using var refused = await GetAsync("/reseller/user-logs?recordTypes=nonsense");
            await AssertCodeAsync(refused, HttpStatusCode.BadRequest, "validation_failed");

            using var refusedBody = await ReadJsonAsync(refused);
            Assert.True(refusedBody.RootElement.GetProperty("errors").TryGetProperty("recordTypes", out _));
        }

        [Fact]
        public async Task EveryOtherMethodOnBothCollectionsAnswersMethodNotAllowed()
        {
            await CreateAndSignInResellerAsync("reseller");

            await using var connection = await Fixture.OpenConnectionAsync();

            var creditCount = await TestDataSeeder.CountCreditLogsAsync(
                connection,
                TestContext.Current.CancellationToken);
            var userCount = await TestDataSeeder.CountUserLogsAsync(
                connection,
                TestContext.Current.CancellationToken);

            var csrf = await GetCsrfTokenAsync();

            foreach (var path in Paths)
            {
                using (var post = await PostJsonAsync(path, new { page = 2 }, csrf))
                {
                    await AssertCodeAsync(post, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var put = await PutJsonAsync(path, new { page = 2 }, csrf))
                {
                    await AssertCodeAsync(put, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var patch = await PatchJsonAsync(path, new { page = 2 }, csrf))
                {
                    await AssertCodeAsync(patch, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }

                using (var delete = await DeleteAsync(path, csrf))
                {
                    await AssertCodeAsync(delete, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
                }
            }

            // None of the refusals wrote or removed anything.
            Assert.Equal(creditCount, await TestDataSeeder.CountCreditLogsAsync(
                connection,
                TestContext.Current.CancellationToken));
            Assert.Equal(userCount, await TestDataSeeder.CountUserLogsAsync(
                connection,
                TestContext.Current.CancellationToken));
        }

        private Task<HttpResponseMessage> GetAsync(string path)
            => Client.GetAsync(path, TestContext.Current.CancellationToken);

        private async Task<Guid> CreateAndSignInResellerAsync(string username)
            => await CreateAndSignInAsync(UserRole.Reseller, username, "Password1");

        /// <summary>Plants one credit row against the reseller that owns it.</summary>
        private Task<Guid> PlantCreditAsync(
            NpgsqlConnection connection,
            Guid resellerId,
            int amount,
            string description,
            DateTimeOffset createdAt)
            => TestDataSeeder.PlantCreditLogAsync(
                connection,
                resellerId,
                null,
                amount,
                description,
                createdAt,
                TestContext.Current.CancellationToken);

        /// <summary>Plants one successful audit row against the account it describes.</summary>
        private Task<Guid> PlantUserLogAsync(
            NpgsqlConnection connection,
            Guid userId,
            UserLogRecordType recordType,
            DateTimeOffset createdAt,
            string description)
            => TestDataSeeder.PlantUserLogAsync(
                connection,
                userId,
                recordType,
                isSuccess: true,
                description,
                createdAt,
                cancellationToken: TestContext.Current.CancellationToken);

        private static DateTimeOffset At(int month, int day)
            => new(2026, month, day, 12, 0, 0, TimeSpan.Zero);

        private static Guid[] Ids(JsonElement items)
            => items
                .EnumerateArray()
                .Select(row => Guid.Parse(row.GetProperty("id").GetString()!))
                .ToArray();
    }
}
