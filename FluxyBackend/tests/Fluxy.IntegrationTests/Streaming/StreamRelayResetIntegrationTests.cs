using System.Net;
using System.Text;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Playlist;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Streaming
{
    /// <summary>
    /// Reset-all active connection endpoints (permission, CSRF, ownership, idempotence,
    /// cancellation of in-flight relays) and connection-log kind/title visibility.
    /// </summary>
    public sealed class StreamRelayResetIntegrationTests : StreamingIntegrationTestBase
    {
        public StreamRelayResetIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AdminResetStampsLiveRowsReturnsCountAndIsIdempotent()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            var oldEnd = Fixture.Clock.GetUtcNow().AddMinutes(-5);
            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-4),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.Series,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-3),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.AudioStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-6),
                    endedAt: oldEnd,
                    cancellationToken: ct);
            }

            // Read the stored pre-reset value at PostgreSQL's timestamptz precision: the seeded
            // DateTimeOffset has 100 ns ticks while timestamptz keeps microseconds, so comparing
            // the written value with oldEnd's raw ticks would fail even though no row was touched.
            var beforeReset = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(3, beforeReset.Count);
            var alreadyEnded = Assert.Single(beforeReset, row => row.EndedAt is not null);
            Assert.Equal(ConnectionStreamKind.AudioStream, alreadyEnded.StreamKind);
            Assert.NotNull(alreadyEnded.EndedAt);
            Assert.Equal(2, beforeReset.Count(row => row.EndedAt is null));

            await CreateAdminAndSignInAsync("reset-admin");
            var csrf = await GetCsrfTokenAsync();

            using (var response = await PostResetAsync(
                       Client,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                using var body = await ReadJsonAsync(response);
                Assert.Equal("connections_reset", body.RootElement.GetProperty("code").GetString());
                Assert.Equal(2, body.RootElement.GetProperty("resetCount").GetInt32());
                Assert.Equal(
                    "2 active connections were reset.",
                    body.RootElement.GetProperty("message").GetString());
            }

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row => Assert.NotNull(row.EndedAt));
            // EndAllLiveForSubscriptionAsync's `ended_at IS NULL` predicate leaves the already
            // ended row byte-for-byte untouched, including its stored microsecond instant.
            Assert.Equal(
                alreadyEnded.EndedAt,
                rows.Single(row => row.Id == alreadyEnded.Id).EndedAt);
            Assert.Equal(2, rows.Count(row => row.EndedAt != alreadyEnded.EndedAt));

            using (var second = await PostResetAsync(
                       Client,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
                using var body = await ReadJsonAsync(second);
                Assert.Equal("connections_reset", body.RootElement.GetProperty("code").GetString());
                Assert.Equal(0, body.RootElement.GetProperty("resetCount").GetInt32());
                Assert.Equal(
                    "0 active connections were reset.",
                    body.RootElement.GetProperty("message").GetString());
            }
        }

        [Fact]
        public async Task AdminResetChecksCsrfFirstAndRequiresEditSubscriptions()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-1),
                    cancellationToken: ct);
            }

            await CreateAdminAndSignInAsync("full-admin");
            using (var missingCsrf = await PostResetAsync(
                       Client,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf: null,
                       ct))
            {
                await AssertCodeAsync(missingCsrf, HttpStatusCode.BadRequest, "csrf_invalid");
            }

            Assert.Equal(1, (await ReadConnectionRowsAsync(subscriptionId, ct)).Count(row => row.EndedAt is null));

            var viewGroup = await CreateGroupAsync(
                "Subscription viewers",
                UserRole.Admin,
                UserStatus.Registered,
                UserPermission.ViewSubscriptions);
            await CreateUserAsync(UserRole.Admin, "view-admin", groupId: viewGroup);
            using var viewerClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Admin, "view-admin", "Password1", viewerClient);
            var viewerCsrf = await GetCsrfTokenAsync(viewerClient);

            using var forbidden = await PostResetAsync(
                viewerClient,
                $"/admin/subscriptions/{subscriptionId}/reset-connections",
                viewerCsrf,
                ct);

            await AssertCodeAsync(forbidden, HttpStatusCode.Forbidden, "permission_denied");
            Assert.Equal(1, (await ReadConnectionRowsAsync(subscriptionId, ct)).Count(row => row.EndedAt is null));
        }

        [Fact]
        public async Task ResellerAndClientResetsNarrowOwnershipAndRefuseForeignOrMissingRowsEqually()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");

            var ownerId = await CreateUserAsync(UserRole.Client, "owner-client");
            var resellerId = await CreateUserAsync(UserRole.Reseller, "owner-reseller");
            var ownPlaylist = NewPlaylistId();
            var ownSubscription = await SeedStreamingSubscriptionAsync(
                ownPlaylist,
                [bouquet],
                ownerId: ownerId,
                issuerId: resellerId);

            var foreignOwner = await CreateUserAsync(UserRole.Client, "foreign-client");
            var foreignReseller = await CreateUserAsync(UserRole.Reseller, "foreign-reseller");
            var foreignPlaylist = NewPlaylistId();
            var foreignSubscription = await SeedStreamingSubscriptionAsync(
                foreignPlaylist,
                [bouquet],
                ownerId: foreignOwner,
                issuerId: foreignReseller);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    ownSubscription,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-1),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    foreignSubscription,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-1),
                    cancellationToken: ct);
            }

            using var resellerClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Reseller, "owner-reseller", "Password1", resellerClient);
            var resellerCsrf = await GetCsrfTokenAsync(resellerClient);

            using (var own = await PostResetAsync(
                       resellerClient,
                       $"/reseller/subscriptions/{ownSubscription}/reset-connections",
                       resellerCsrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, own.StatusCode);
                Assert.True(own.Headers.CacheControl?.NoStore ?? false);
                using var body = await ReadJsonAsync(own);
                Assert.Equal("connections_reset", body.RootElement.GetProperty("code").GetString());
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            using (var foreign = await PostResetAsync(
                       resellerClient,
                       $"/reseller/subscriptions/{foreignSubscription}/reset-connections",
                       resellerCsrf,
                       ct))
            {
                await AssertCodeAsync(foreign, HttpStatusCode.NotFound, "subscription_not_found");
            }

            var missingId = Guid.NewGuid();
            using (var missing = await PostResetAsync(
                       resellerClient,
                       $"/reseller/subscriptions/{missingId}/reset-connections",
                       resellerCsrf,
                       ct))
            {
                await AssertCodeAsync(missing, HttpStatusCode.NotFound, "subscription_not_found");
            }

            Assert.Equal(1, (await ReadConnectionRowsAsync(foreignSubscription, ct)).Count(row => row.EndedAt is null));

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    ownSubscription,
                    ConnectionStreamKind.AudioStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow(),
                    cancellationToken: ct);
            }

            using var clientClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Client, "owner-client", "Password1", clientClient);
            var clientCsrf = await GetCsrfTokenAsync(clientClient);

            using (var own = await PostResetAsync(
                       clientClient,
                       $"/client/subscriptions/{ownSubscription}/reset-connections",
                       clientCsrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, own.StatusCode);
                using var body = await ReadJsonAsync(own);
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            using (var foreign = await PostResetAsync(
                       clientClient,
                       $"/client/subscriptions/{foreignSubscription}/reset-connections",
                       clientCsrf,
                       ct))
            {
                await AssertCodeAsync(foreign, HttpStatusCode.NotFound, "subscription_not_found");
            }

            using (var missing = await PostResetAsync(
                       clientClient,
                       $"/client/subscriptions/{missingId}/reset-connections",
                       clientCsrf,
                       ct))
            {
                await AssertCodeAsync(missing, HttpStatusCode.NotFound, "subscription_not_found");
            }

            using var missingCsrf = await PostResetAsync(
                resellerClient,
                $"/reseller/subscriptions/{ownSubscription}/reset-connections",
                csrf: null,
                ct);
            await AssertCodeAsync(missingCsrf, HttpStatusCode.BadRequest, "csrf_invalid");
        }

        [Fact]
        public async Task ResetCancelsAnInFlightRelayAndEndsItsRow()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(
                200,
                ContentType: "video/mp2t",
                WriteBody: async (stream, token) =>
                {
                    var chunk = Encoding.ASCII.GetBytes(new string('x', 4096));

                    while (true)
                    {
                        await stream.WriteAsync(chunk, token);
                        await stream.FlushAsync(token);
                        started.TrySetResult();
                        await Task.Delay(50, token);
                    }
                }));

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "Long",
                VideoStreamType.OnDemand,
                [server.Url("/long")]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            var relayResponse = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/ts",
                cancellationToken: ct);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var live = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Single(live);
            Assert.Null(live[0].EndedAt);

            await CreateUserAsync(UserRole.Admin, "reset-cancel-admin");
            using var adminClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Admin, "reset-cancel-admin", "Password1", adminClient);
            var csrf = await GetCsrfTokenAsync(adminClient);

            using (var reset = await PostResetAsync(
                       adminClient,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                using var body = await ReadJsonAsync(reset);
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            var ended = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Single(ended);
            Assert.NotNull(ended[0].EndedAt);

            var relayStream = await relayResponse.Content.ReadAsStreamAsync(ct);
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(TimeSpan.FromSeconds(5));
            var buffer = new byte[8192];
            var completed = false;
            var timedOut = false;

            while (!completed)
            {
                try
                {
                    var read = await relayStream.ReadAsync(buffer.AsMemory(), readCts.Token);

                    if (read == 0)
                    {
                        completed = true;
                    }
                }
                catch (IOException)
                {
                    completed = true;
                }
                catch (OperationCanceledException)
                {
                    timedOut = true;
                    break;
                }
            }

            relayResponse.Dispose();
            Assert.False(timedOut);
            Assert.True(completed);
        }

        [Fact]
        public async Task ResetCancelsLivePreHeaderSourceSelectionAndEndsRowCleanly()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var headersPending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = async (_, token) =>
            {
                headersPending.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new UpstreamResponse(200);
            };

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "PendingHeaders",
                VideoStreamType.OnDemand,
                [server.Url("/pending-headers")]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            var pendingRequest = SendStreamAsync(
                $"/live/{playlist}/{videoId}/ts",
                cancellationToken: ct);
            await headersPending.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            var liveRow = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.Null(liveRow.EndedAt);

            await CreateUserAsync(UserRole.Admin, "preheader-live-admin");
            using var adminClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Admin, "preheader-live-admin", "Password1", adminClient);
            var csrf = await GetCsrfTokenAsync(adminClient);

            using (var reset = await PostResetAsync(
                       adminClient,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                using var body = await ReadJsonAsync(reset);
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            using var response = await pendingRequest.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var ended = Assert.Single(rows);
            Assert.NotNull(ended.EndedAt);
        }

        [Fact]
        public async Task ResetCancelsVodRangePreHeaderSourceSelectionAndEndsRowCleanly()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var headersPending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = async (_, token) =>
            {
                headersPending.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new UpstreamResponse(200);
            };

            var bouquet = await CreateBouquetAsync("B");
            var vodId = await CreateStreamingVodAsync(
                "PendingVod",
                VodType.Relay,
                server.Url("/pending-vod"));
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            var pendingRequest = SendStreamAsync(
                $"/vod/{playlist}/{vodId}",
                range: "bytes=0-9",
                cancellationToken: ct);
            await headersPending.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            var liveRow = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.Equal(ConnectionStreamKind.Vod, liveRow.StreamKind);
            Assert.Equal(vodId, liveRow.StreamId);
            Assert.Null(liveRow.EndedAt);

            await CreateUserAsync(UserRole.Admin, "preheader-vod-admin");
            using var adminClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Admin, "preheader-vod-admin", "Password1", adminClient);
            var csrf = await GetCsrfTokenAsync(adminClient);

            using (var reset = await PostResetAsync(
                       adminClient,
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       csrf,
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                using var body = await ReadJsonAsync(reset);
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            using var response = await pendingRequest.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var ended = Assert.Single(rows);
            Assert.NotNull(ended.EndedAt);
        }

        [Fact]
        public async Task ConnectionLogAcceptsNewKindsAndResolvesTheirTitles()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            var vodId = await CreateStreamingVodAsync("Movie Title", VodType.Relay, "https://cdn.example/vod.mp4");
            var seriesId = await CreateStreamingSeriesAsync("Show Name");
            var namedEpisode = await CreateStreamingEpisodeAsync(
                seriesId,
                1,
                1,
                "Pilot",
                EpisodeType.Relay,
                "https://cdn.example/e1.mp4");
            var unnamedEpisode = await CreateStreamingEpisodeAsync(
                seriesId,
                2,
                3,
                null,
                EpisodeType.Relay,
                "https://cdn.example/e2.mp4");
            var videoId = await CreateStreamingVideoAsync(
                "Live Channel",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);

            var started = Fixture.Clock.GetUtcNow().AddMinutes(-1);
            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.Vod,
                    vodId,
                    started,
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.Series,
                    namedEpisode,
                    started.AddSeconds(1),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.Series,
                    unnamedEpisode,
                    started.AddSeconds(2),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.Timeshift,
                    videoId,
                    started.AddSeconds(3),
                    cancellationToken: ct);
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.VideoStream,
                    videoId,
                    started.AddSeconds(4),
                    cancellationToken: ct);
            }

            await CreateAdminAndSignInAsync("logs-admin");

            using (var vod = await Client.GetAsync(
                       $"/admin/connection-logs?kind=vod&state=all&subscriptionId={subscriptionId}",
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, vod.StatusCode);
                using var body = await ReadJsonAsync(vod);
                var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("vod", item.GetProperty("streamKind").GetString());
                Assert.Equal("Movie Title", item.GetProperty("streamTitle").GetString());
            }

            using (var series = await Client.GetAsync(
                       $"/admin/connection-logs?kind=series&state=all&subscriptionId={subscriptionId}",
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, series.StatusCode);
                using var body = await ReadJsonAsync(series);
                var items = body.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(2, items.Length);

                foreach (var item in items)
                {
                    Assert.Equal("series", item.GetProperty("streamKind").GetString());
                    var id = Guid.Parse(item.GetProperty("streamId").GetString()!);

                    if (id == namedEpisode)
                    {
                        Assert.Equal("Pilot", item.GetProperty("streamTitle").GetString());
                    }
                    else if (id == unnamedEpisode)
                    {
                        Assert.Equal("Show Name S02E03", item.GetProperty("streamTitle").GetString());
                    }
                    else
                    {
                        Assert.Fail("Unexpected series row.");
                    }
                }
            }

            using (var timeshift = await Client.GetAsync(
                       $"/admin/connection-logs?kind=timeshift&state=all&subscriptionId={subscriptionId}",
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, timeshift.StatusCode);
                using var body = await ReadJsonAsync(timeshift);
                var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("timeshift", item.GetProperty("streamKind").GetString());
                Assert.Equal("Live Channel", item.GetProperty("streamTitle").GetString());
            }

            using (var video = await Client.GetAsync(
                       $"/admin/connection-logs?kind=video&state=all&subscriptionId={subscriptionId}",
                       ct))
            {
                Assert.Equal(HttpStatusCode.OK, video.StatusCode);
                using var body = await ReadJsonAsync(video);
                var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("video", item.GetProperty("streamKind").GetString());
                Assert.Equal("Live Channel", item.GetProperty("streamTitle").GetString());
            }

            using var clientClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Client, "owner-" + playlist[..12], "Password1", clientClient);
            using var clientLogs = await clientClient.GetAsync(
                $"/client/connection-logs?kind=vod&state=all&subscriptionId={subscriptionId}",
                ct);
            Assert.Equal(HttpStatusCode.OK, clientLogs.StatusCode);
            using var clientBody = await ReadJsonAsync(clientLogs);
            var clientItem = Assert.Single(clientBody.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("Movie Title", clientItem.GetProperty("streamTitle").GetString());
        }

        [Fact]
        public async Task PlanDerivedCeilingRefusesWhenALiveRowExistsAndRecordsTooManyConnections()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(
                200,
                Encoding.ASCII.GetBytes("body"),
                ContentType: "video/mp2t"));

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                [server.Url("/live")]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var planId = await CreatePlanAsync(
                "Ceiling plan " + Guid.NewGuid().ToString("N")[..8],
                [bouquet],
                outputMpegTs: true,
                outputHls: true,
                maxConnections: 1);
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                maxConnections: 5,
                tariffPlanId: planId);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var liveId = await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-1),
                    cancellationToken: ct);
                _ = liveId;
            }

            using (var limit = await SendStreamAsync(
                       $"/live/{playlist}/{videoId}/ts",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, limit.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(limit, ct));
                Assert.True(limit.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Empty(server.Requests);
            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var liveRow = Assert.Single(rows);
            Assert.Null(liveRow.EndedAt);

            await CreateAdminAndSignInAsync("limit-admin");
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal("too_many_connections", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task ConcurrentStartsAtTheCeilingAdmitExactlyOneConnection()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var upstreamStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = async (_, _) =>
            {
                upstreamStarted.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
                return new UpstreamResponse(
                    200,
                    Encoding.ASCII.GetBytes("body"),
                    ContentType: "video/mp2t");
            };

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                [server.Url("/live")]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var planId = await CreatePlanAsync(
                "Concurrent plan " + Guid.NewGuid().ToString("N")[..8],
                [bouquet],
                outputMpegTs: true,
                outputHls: true,
                maxConnections: 1);
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                maxConnections: 5,
                tariffPlanId: planId);

            var firstTask = SendStreamAsync($"/live/{playlist}/{videoId}/ts", cancellationToken: ct);
            var secondTask = SendStreamAsync($"/live/{playlist}/{videoId}/ts", cancellationToken: ct);

            await upstreamStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var loserTask = await Task.WhenAny(firstTask, secondTask);
            var winnerTask = loserTask == firstTask ? secondTask : firstTask;

            using (var loser = await loserTask)
            {
                Assert.Equal(HttpStatusCode.NotFound, loser.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(loser, ct));
            }

            Assert.Equal(1, await CountConnectionRowsAsync(subscriptionId));
            Assert.Single(server.Requests);

            release.TrySetResult();

            using (var winner = await winnerTask.WaitAsync(TimeSpan.FromSeconds(10), ct))
            {
                Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
                Assert.Equal("body", await ReadBodyAsync(winner, ct));
            }

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var row = Assert.Single(rows);
            Assert.NotNull(row.EndedAt);
        }

        private static async Task<HttpResponseMessage> PostResetAsync(
            HttpClient client,
            string path,
            string? csrf,
            CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path);

            if (csrf is not null)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
            }

            return await client.SendAsync(request, cancellationToken);
        }
    }
}

