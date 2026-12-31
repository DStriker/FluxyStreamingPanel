using System.Globalization;
using System.Net;
using System.Text;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Streaming;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Archive
{
    /// <summary>
    /// Real-pipeline public /timeshift endpoint: dual access, strict wire parameters, neutral
    /// refusals and failure rows, outward-snapped 200/206 across recording/chunk boundaries,
    /// malformed/multiple Range, 416 with no row, Timeshift connection row/limit/reset and no-store.
    /// </summary>
    public sealed class TimeshiftEndpointIntegrationTests : ArchiveIntegrationTestBase
    {
        private const string NotFoundBody =
            "{\"code\":\"timeshift_not_found\",\"message\":\"There is no playable archive for this request.\"}";

        private const string Mac = "AA:BB:CC:DD:EE:FF";
        private const string PlayToken = "timeshift-play-token";

        private static readonly Guid MainServerId = Fluxy.Core.Servers.Utils.MainServer.Id;

        public TimeshiftEndpointIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task PlaylistRequestServes200And206AcrossRecordingsWithHeadersAndTimeshiftRow()
        {
            var ct = TestContext.Current.CancellationToken;
            var scenario = await SeedScenarioAsync();
            var path = $"/timeshift/{scenario.Playlist}/{scenario.StreamId}/1/{scenario.StartSegment}";

            using (var response = await SendStreamAsync(path, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("video/mp2t", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal(8, response.Content.Headers.ContentLength);
                Assert.Contains("bytes", response.Headers.AcceptRanges);
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                Assert.False(response.Content.Headers.Contains("Content-Range"));
                Assert.False(response.Content.Headers.Contains("Content-Disposition"));
                Assert.Equal("AAAABBBB", await ReadBodyAsync(response, ct));
            }

            var firstRows = await ReadConnectionRowsAsync(scenario.SubscriptionId, ct);
            var first = Assert.Single(firstRows);
            Assert.Equal(ConnectionStreamKind.Timeshift, first.StreamKind);
            Assert.Equal(scenario.StreamId, first.StreamId);
            Assert.Equal(MainServerId, first.ServerId);
            Assert.Equal(8888, first.BroadcastPid);
            Assert.Equal("203.0.113.5", first.Ip);

            using (var partial = await SendStreamAsync(path, range: "bytes=3-5", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
                Assert.Equal("video/mp2t", partial.Content.Headers.ContentType?.MediaType);
                Assert.Equal(3, partial.Content.Headers.ContentLength);
                Assert.Equal("bytes 3-5/8", partial.Content.Headers.ContentRange?.ToString());
                Assert.Contains("bytes", partial.Headers.AcceptRanges);
                Assert.True(partial.Headers.CacheControl?.NoStore ?? false);
                Assert.False(partial.Content.Headers.Contains("Content-Disposition"));
                Assert.Equal("ABB", await ReadBodyAsync(partial, ct));
            }

            var rows = await ReadConnectionRowsAsync(scenario.SubscriptionId, ct);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row => Assert.Equal(ConnectionStreamKind.Timeshift, row.StreamKind));

            // An offset spelling with percent-encoded plus and colons resolves to the same instant.
            var local = scenario.WindowStart.ToOffset(TimeSpan.FromHours(2));
            var offsetSegment = Uri.EscapeDataString(
                local.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
            using var offsetResponse = await SendStreamAsync(
                $"/timeshift/{scenario.Playlist}/{scenario.StreamId}/1/{offsetSegment}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, offsetResponse.StatusCode);
            Assert.Equal("AAAABBBB", await ReadBodyAsync(offsetResponse, ct));
        }

        [Fact]
        public async Task UnsatisfiableRange416OpensNoRowAndMalformedOrMultipleRangeServesFull200()
        {
            var ct = TestContext.Current.CancellationToken;
            var scenario = await SeedScenarioAsync();
            var path = $"/timeshift/{scenario.Playlist}/{scenario.StreamId}/1/{scenario.StartSegment}";

            var failuresBefore = (await ReadFailuresAsync()).Count;
            using (var unsatisfied = await SendStreamAsync(path, range: "bytes=8-9", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, unsatisfied.StatusCode);
                Assert.Equal("bytes */8", unsatisfied.Content.Headers.ContentRange?.ToString());
                Assert.True(unsatisfied.Content.Headers.ContentLength is null or 0);
                Assert.True(unsatisfied.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal(string.Empty, await ReadBodyAsync(unsatisfied, ct));
            }

            Assert.Empty(await ReadConnectionRowsAsync(scenario.SubscriptionId, ct));
            Assert.Equal(failuresBefore, (await ReadFailuresAsync()).Count);

            using (var malformed = await SendStreamAsync(path, range: "bytes=0-1,3-4", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, malformed.StatusCode);
                Assert.Equal("AAAABBBB", await ReadBodyAsync(malformed, ct));
            }

            var row = Assert.Single(await ReadConnectionRowsAsync(scenario.SubscriptionId, ct));
            Assert.Equal(ConnectionStreamKind.Timeshift, row.StreamKind);
        }

        [Fact]
        public async Task RefusalsAreNeutralNoStoreWithExistingReasonsAndFailureRows()
        {
            var ct = TestContext.Current.CancellationToken;
            var scenario = await SeedScenarioAsync();
            var basePath = $"/timeshift/{scenario.Playlist}/{scenario.StreamId}";

            await AssertRefusedAsync(
                $"{basePath}/1/{scenario.WindowStart.AddDays(-2):yyyy-MM-ddTHH:mm:ssZ}",
                ApiRequestFailureReason.StreamUnavailable,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"{basePath}/2/{scenario.WindowStart.AddSeconds(-1):yyyy-MM-ddTHH:mm:ssZ}",
                ApiRequestFailureReason.StreamUnavailable,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"{basePath}/0/{scenario.StartSegment}",
                ApiRequestFailureReason.AuthFailed,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"{basePath}/1/not-a-date",
                ApiRequestFailureReason.AuthFailed,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"/timeshift/{scenario.Playlist}/not-a-guid/1/{scenario.StartSegment}",
                ApiRequestFailureReason.UnknownId,
                scenario.Playlist,
                ct);

            var stopped = await CreateStreamingVideoAsync(
                "Stopped archive",
                VideoStreamType.Permanent,
                ["https://cdn.example/stopped.ts"],
                VideoStreamStatus.Stopped);
            await SetArchiveAsync(stopped, 7);
            var disabled = await CreateStreamingVideoAsync(
                "Disabled archive",
                VideoStreamType.Permanent,
                ["https://cdn.example/disabled.ts"],
                VideoStreamStatus.Running);
            await SetArchiveAsync(disabled, 0);
            var foreign = await CreateStreamingVideoAsync(
                "Foreign archive",
                VideoStreamType.Permanent,
                ["https://cdn.example/foreign.ts"],
                VideoStreamStatus.Running);
            await SetArchiveAsync(foreign, 7);

            // Gap between contiguous-coverage recordings fails closed before any connection.
            var gapStream = await CreateStreamingVideoAsync(
                "Gap archive",
                VideoStreamType.Permanent,
                ["https://cdn.example/gap.ts"],
                VideoStreamStatus.Running);
            await SetArchiveAsync(gapStream, 7);
            await SeedRecordingAsync(
                gapStream,
                (scenario.WindowStart.AddSeconds(-2), scenario.WindowStart.AddSeconds(5), "GAP1"));
            await SeedRecordingAsync(
                gapStream,
                (scenario.WindowStart.AddSeconds(10), scenario.WindowEnd.AddSeconds(3), "GAP2"));

            // Replace the bouquet content once with every stream that must be visible; the foreign
            // stream is deliberately left outside the bouquet.
            await SetBouquetContentAsync(
                scenario.BouquetId,
                ContentType.VideoStream,
                scenario.StreamId,
                stopped,
                disabled,
                gapStream);

            await AssertRefusedAsync(
                $"/timeshift/{scenario.Playlist}/{stopped}/1/{scenario.StartSegment}",
                ApiRequestFailureReason.UnknownId,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"/timeshift/{scenario.Playlist}/{disabled}/1/{scenario.StartSegment}",
                ApiRequestFailureReason.UnknownId,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"/timeshift/{scenario.Playlist}/{foreign}/1/{scenario.StartSegment}",
                ApiRequestFailureReason.UnknownId,
                scenario.Playlist,
                ct);
            await AssertRefusedAsync(
                $"/timeshift/{scenario.Playlist}/{gapStream}/1/{scenario.StartSegment}",
                ApiRequestFailureReason.StreamUnavailable,
                scenario.Playlist,
                ct);

            // Effective plan without MPEG-TS refuses with auth_failed before a connection.
            var hlsOnlyPlaylist = NewPlaylistId();
            var hlsOnlySubscription = await SeedStreamingSubscriptionAsync(
                hlsOnlyPlaylist,
                [scenario.BouquetId],
                outputFormats: SubscriptionOutputFormat.Hls);
            await AssertRefusedAsync(
                $"/timeshift/{hlsOnlyPlaylist}/{scenario.StreamId}/1/{scenario.StartSegment}",
                ApiRequestFailureReason.AuthFailed,
                hlsOnlyPlaylist,
                ct);

            Assert.Empty(await ReadConnectionRowsAsync(scenario.SubscriptionId, ct));
            Assert.Empty(await ReadConnectionRowsAsync(hlsOnlySubscription, ct));

            var failures = await ReadFailuresAsync();
            Assert.All(
                failures,
                failure => Assert.Equal("The requested archive is not available.", failure.Description));
            Assert.All(
                failures,
                failure =>
                {
                    Assert.DoesNotContain("archive/", failure.SubscriptionData ?? string.Empty);
                    Assert.DoesNotContain("recordings", failure.SubscriptionData ?? string.Empty);
                    Assert.DoesNotContain("AAAABBBB", failure.SubscriptionData ?? string.Empty);
                });
            Assert.Contains(failures, failure => failure.Reason == ApiRequestFailureReason.UnknownId);
            Assert.Contains(failures, failure => failure.Reason == ApiRequestFailureReason.AuthFailed);
            Assert.Contains(failures, failure => failure.Reason == ApiRequestFailureReason.StreamUnavailable);
        }

        [Fact]
        public async Task MacPlayTokenWorksLimitRefusesAndResetAllIncludesTimeshiftRow()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlist = NewPlaylistId();
            var bouquet = await CreateBouquetAsync("Mac TS B");
            var streamId = await CreateStreamingVideoAsync(
                "Mac TS stream",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Running);
            await SetArchiveAsync(streamId, 7, processPid: 9999);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                maxConnections: 1,
                magMac: Mac,
                playToken: PlayToken);
            var seed = await SeedWindowForStreamAsync(streamId);
            var path = $"/timeshift/{Mac}/{streamId}/1/{seed.StartSegment}?play_token={PlayToken}";

            using (var ok = await SendStreamAsync(path, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
                Assert.Equal("AAAABBBB", await ReadBodyAsync(ok, ct));
            }

            var rowsAfterOk = await ReadConnectionRowsAsync(subscriptionId, ct);
            var first = Assert.Single(rowsAfterOk);
            Assert.Equal(ConnectionStreamKind.Timeshift, first.StreamKind);
            Assert.Equal(9999, first.BroadcastPid);
            await WaitUntilAsync(async () =>
                (await ReadConnectionRowsAsync(subscriptionId, ct))[0].EndedAt is not null);

            var seededLive = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.VideoStream, streamId);
            var countBeforeLimit = (await ReadConnectionRowsAsync(subscriptionId, ct)).Count;
            var failureIdsBeforeLimit = (await ReadFailuresAsync()).Select(failure => failure.Id).ToHashSet();
            using (var limited = await SendStreamAsync(path, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, limited.StatusCode);
                Assert.Equal(NotFoundBody, await ReadBodyAsync(limited, ct));
                Assert.True(limited.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(countBeforeLimit, (await ReadConnectionRowsAsync(subscriptionId, ct)).Count);
            var limitFailures = (await ReadFailuresAsync())
                .Where(failure => !failureIdsBeforeLimit.Contains(failure.Id))
                .ToList();
            var limitFailure = Assert.Single(limitFailures);
            Assert.Equal(ApiRequestFailureReason.TooManyConnections, limitFailure.Reason);
            Assert.Equal(Mac, limitFailure.SubscriptionData);
            Assert.DoesNotContain(PlayToken, limitFailure.SubscriptionData ?? string.Empty);
            Assert.Equal("The requested archive is not available.", limitFailure.Description);

            var liveTimeshift = await SeedLiveConnectionAsync(subscriptionId, ConnectionStreamKind.Timeshift, streamId);
            await CreateAdminAndSignInAsync("ts-reset-admin");
            var csrf = await GetCsrfTokenAsync();
            using (var reset = await PostJsonAsync(
                       $"/admin/subscriptions/{subscriptionId}/reset-connections",
                       new { },
                       csrf))
            {
                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                using var body = await ReadJsonAsync(reset);
                Assert.Equal("connections_reset", body.RootElement.GetProperty("code").GetString());
                Assert.Equal(2, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            Assert.False(await IsConnectionLiveAsync(seededLive));
            Assert.False(await IsConnectionLiveAsync(liveTimeshift));
            var allRows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.All(allRows, row => Assert.NotNull(row.EndedAt));

            var failureIdsBeforeWrong = (await ReadFailuresAsync()).Select(failure => failure.Id).ToHashSet();
            var rowsBeforeWrong = allRows.Count;
            using (var wrong = await SendStreamAsync(
                       $"/timeshift/{Mac}/{streamId}/1/{seed.StartSegment}?play_token=wrong-token",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
                Assert.Equal(NotFoundBody, await ReadBodyAsync(wrong, ct));
                Assert.True(wrong.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(rowsBeforeWrong, (await ReadConnectionRowsAsync(subscriptionId, ct)).Count);
            var guardFailures = (await ReadFailuresAsync())
                .Where(failure => !failureIdsBeforeWrong.Contains(failure.Id))
                .ToList();
            Assert.All(
                guardFailures,
                failure =>
                {
                    Assert.DoesNotContain("wrong-token", failure.SubscriptionData ?? string.Empty);
                    Assert.DoesNotContain(PlayToken, failure.SubscriptionData ?? string.Empty);
                    Assert.DoesNotContain("wrong-token", failure.Description);
                    Assert.DoesNotContain(PlayToken, failure.Description);
                });
        }

        [Fact]
        public async Task CorruptManifestFailsClosedNeutral404BeforeConnection()
        {
            var ct = TestContext.Current.CancellationToken;
            var scenario = await SeedScenarioAsync();
            var store = ArchiveStore;
            var firstRow = (await ReadArchiveRowsAsync(scenario.StreamId)).First();
            File.WriteAllText(store.ManifestPath(scenario.StreamId, firstRow.Id), "not json");

            using var response = await SendStreamAsync(
                $"/timeshift/{scenario.Playlist}/{scenario.StreamId}/1/{scenario.StartSegment}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(NotFoundBody, await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Empty(await ReadConnectionRowsAsync(scenario.SubscriptionId, ct));
        }

        private async Task AssertRefusedAsync(
            string path,
            ApiRequestFailureReason reason,
            string access,
            CancellationToken cancellationToken)
        {
            var beforeIds = (await ReadFailuresAsync()).Select(failure => failure.Id).ToHashSet();
            using var response = await SendStreamAsync(path, cancellationToken: cancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(NotFoundBody, await ReadBodyAsync(response, cancellationToken));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.False(response.Content.Headers.Contains("Content-Disposition"));
            var failures = (await ReadFailuresAsync())
                .Where(failure => !beforeIds.Contains(failure.Id))
                .ToList();
            var failure = Assert.Single(failures);
            Assert.True(
                reason == failure.Reason,
                $"{path}: expected {reason} got {failure.Reason} data={failure.SubscriptionData} desc={failure.Description}");
            Assert.Equal(access, failure.SubscriptionData);
            Assert.Equal("The requested archive is not available.", failure.Description);
            Assert.DoesNotContain("/", failure.Description);
        }

        private async Task<Scenario> SeedScenarioAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("TS B");
            var streamId = await CreateStreamingVideoAsync(
                "TS stream",
                VideoStreamType.Permanent,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Running);
            await SetArchiveAsync(streamId, 7, processPid: 8888);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);
            var window = await SeedWindowForStreamAsync(streamId);
            _ = ct;

            return new Scenario(
                bouquet,
                streamId,
                playlist,
                subscriptionId,
                window.WindowStart,
                window.WindowEnd,
                window.StartSegment);
        }

        private async Task<WindowSeed> SeedWindowForStreamAsync(Guid streamId)
        {
            var now = Fixture.Clock.GetUtcNow();
            var nowSeconds = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
            var windowEnd = nowSeconds.AddSeconds(-5);
            var windowStart = windowEnd.AddMinutes(-1);
            await SeedRecordingAsync(
                streamId,
                (windowStart.AddSeconds(-2), windowStart.AddSeconds(20), "AAAA"));
            await SeedRecordingAsync(
                streamId,
                (windowStart.AddSeconds(20), windowEnd.AddSeconds(3), "BBBB"));
            var startSegment = Uri.EscapeDataString(
                windowStart.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

            return new WindowSeed(windowStart, windowEnd, startSegment);
        }

        private async Task<IReadOnlyList<FailureRow>> ReadFailuresAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new Npgsql.NpgsqlCommand(
                "select id, reason, subscription_data, description from api_request_failures " +
                "order by created_at, id",
                connection);
            var rows = new List<FailureRow>();
            await using var reader = await command.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                rows.Add(new FailureRow(
                    reader.GetGuid(0),
                    (ApiRequestFailureReason)reader.GetInt16(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3)));
            }

            return rows;
        }

        private sealed record WindowSeed(DateTimeOffset WindowStart, DateTimeOffset WindowEnd, string StartSegment);

        private sealed record Scenario(
            Guid BouquetId,
            Guid StreamId,
            string Playlist,
            Guid SubscriptionId,
            DateTimeOffset WindowStart,
            DateTimeOffset WindowEnd,
            string StartSegment);

        private sealed record FailureRow(
            Guid Id,
            ApiRequestFailureReason Reason,
            string? SubscriptionData,
            string Description);
    }
}
