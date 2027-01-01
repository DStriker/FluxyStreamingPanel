using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Streaming;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// create_link cmd validation, atomic PlayToken rotation and P3a stream-link verification.
    /// </summary>
    public sealed class PortalCreateLinkIntegrationTests : StreamingIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:41";
        private const string PlayToken = "initial-token";

        public PortalCreateLinkIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task CreateLinkMintsRotatesAndP3aRejectsOldTokens()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            server.Handler = (request, _) => Task.FromResult(request.Path switch
            {
                "/source.ts" => new UpstreamResponse(200, System.Text.Encoding.ASCII.GetBytes("video-bytes"), ContentType: "video/mp2t"),
                "/vod" => new UpstreamResponse(200, System.Text.Encoding.ASCII.GetBytes("vod-bytes"), ContentType: "video/mp4"),
                "/episode" => new UpstreamResponse(200, System.Text.Encoding.ASCII.GetBytes("episode-bytes"), ContentType: "video/mp4"),
                _ => new UpstreamResponse(404)
            });

            var bouquet = await CreateBouquetAsync("Main");
            var videoId = await CreateStreamingVideoAsync("News", VideoStreamType.OnDemand, [server.Url("/source.ts")]);
            var hiddenVideoId = await CreateStreamingVideoAsync("Hidden", VideoStreamType.OnDemand, [server.Url("/source.ts")], status: VideoStreamStatus.Stopped);
            var vodId = await CreateStreamingVodAsync("Movie", VodType.Relay, server.Url("/vod"));
            var seriesId = await CreateStreamingSeriesAsync("Show");
            var episodeId = await CreateStreamingEpisodeAsync(seriesId, 1, 1, "Episode", EpisodeType.Relay, server.Url("/episode"));
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
            await SetBouquetContentAsync(bouquet, ContentType.Series, seriesId);

            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                magMac: Mac,
                playToken: PlayToken);

            var (token, _) = await HandshakeAsync(Mac, ct);
            await ProfileAsync(Mac, token, ct);

            async Task<string> CreateLinkAsync(string type, string cmd)
            {
                using var response = await SendPortalAsync(
                    type,
                    "create_link",
                    Mac,
                    token,
                    extraQuery: "cmd=" + Uri.EscapeDataString(cmd ?? string.Empty),
                    tokenAsBearer: true,
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                return document.RootElement.GetProperty("js").GetRawText();
            }

            string token1 = string.Empty;
            string token2 = string.Empty;
            string token3 = string.Empty;

            // ITV link minted, stored atomically and immediately usable on P3a.
            using (var link = JsonDocument.Parse(await CreateLinkAsync("itv", $"http://localhost/ch/{videoId}")))
            {
                Assert.Equal(0, link.RootElement.GetProperty("storage_id").GetInt32());
                var url = link.RootElement.GetProperty("cmd").GetString()!;
                token1 = TokenOf(url);
                Assert.Equal(64, token1.Length);
                Assert.Equal(token1, await ReadPlayTokenAsync(subscriptionId));
                Assert.StartsWith($"http://localhost/live/{Mac}/{videoId}?play_token=", url);

                // Old token fails neutral 404; new token relays bytes; playlist id without token works.
                using (var oldToken = await SendStreamAsync($"/live/{Mac}/{videoId}/ts?play_token={PlayToken}", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.NotFound, oldToken.StatusCode);
                    Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(oldToken, ct));
                }

                using (var newToken = await SendStreamAsync($"/live/{Mac}/{videoId}/ts?play_token={token1}", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, newToken.StatusCode);
                    Assert.Equal("video-bytes", await ReadBodyAsync(newToken, ct));
                }

                using (var playlistLink = await SendStreamAsync($"/live/{playlist}/{videoId}/ts", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, playlistLink.StatusCode);
                    Assert.Equal("video-bytes", await ReadBodyAsync(playlistLink, ct));
                }
            }

            // VOD link rotation: the previous token stops working immediately.
            using (var link = JsonDocument.Parse(await CreateLinkAsync("vod", $"http://localhost/vod/{vodId}")))
            {
                var url = link.RootElement.GetProperty("cmd").GetString()!;
                token2 = TokenOf(url);
                Assert.StartsWith($"http://localhost/vod/{Mac}/{vodId}?play_token=", url);
                Assert.NotEqual(token1, token2);
                Assert.Equal(token2, await ReadPlayTokenAsync(subscriptionId));
            }

            using (var oldLive = await SendStreamAsync($"/live/{Mac}/{videoId}/ts?play_token={token1}", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, oldLive.StatusCode);
            }

            using (var vod = await SendStreamAsync($"/vod/{Mac}/{vodId}?play_token={token2}", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, vod.StatusCode);
                Assert.Equal("vod-bytes", await ReadBodyAsync(vod, ct));
            }

            // Series link rotation.
            using (var link = JsonDocument.Parse(await CreateLinkAsync("series", $"http://localhost/episode/{episodeId}")))
            {
                var url = link.RootElement.GetProperty("cmd").GetString()!;
                token3 = TokenOf(url);
                Assert.StartsWith($"http://localhost/series/{Mac}/{episodeId}?play_token=", url);
                Assert.NotEqual(token2, token3);
                Assert.Equal(token3, await ReadPlayTokenAsync(subscriptionId));
            }

            using (var oldVod = await SendStreamAsync($"/vod/{Mac}/{vodId}?play_token={token2}", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, oldVod.StatusCode);
            }

            using (var series = await SendStreamAsync($"/series/{Mac}/{episodeId}?play_token={token3}", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, series.StatusCode);
                Assert.Equal("episode-bytes", await ReadBodyAsync(series, ct));
            }

            // Invalid commands, foreign hosts, mismatched types and hidden targets never touch the token.
            foreach (var (type, cmd) in new[]
            {
                ("itv", $"http://evil.example/ch/{videoId}"),
                ("itv", $"http://localhost/vod/{vodId}"),
                ("itv", $"http://localhost/ch/{hiddenVideoId}"),
                ("vod", $"http://localhost/vod/{Guid.NewGuid()}"),
                ("series", "http://localhost/episode/not-a-guid"),
                ("itv", $"http://localhost/ch/{videoId}?x=1"),
                ("itv", $"http://localhost/ch/{videoId}/extra"),
                ("itv", null!)
            })
            {
                var js = await CreateLinkAsync(type, cmd);
                using var document = JsonDocument.Parse(js);
                Assert.Equal("nothing_to_play", document.RootElement.GetProperty("error").GetString());
                Assert.Equal(token3, await ReadPlayTokenAsync(subscriptionId));
            }
        }

        private async Task<string?> ReadPlayTokenAsync(Guid subscriptionId)
        {
            var ct = TestContext.Current.CancellationToken;
            return await ExecuteScalarAsync<string>(
                "select play_token from subscriptions where id = @id",
                ct,
                ("@id", subscriptionId));
        }

        private static string TokenOf(string url)
        {
            var index = url.IndexOf("play_token=", StringComparison.Ordinal);
            Assert.True(index >= 0, url);
            return url[(index + "play_token=".Length)..];
        }

        private async Task<(string Token, string Random)> HandshakeAsync(
            string mac,
            CancellationToken cancellationToken)
        {
            using var response = await SendPortalAsync(
                "stb", "handshake", mac, null, tokenAsBearer: false, cancellationToken: cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var js = document.RootElement.GetProperty("js");
            return (js.GetProperty("token").GetString()!, js.GetProperty("random").GetString()!);
        }

        private async Task ProfileAsync(string mac, string token, CancellationToken cancellationToken)
        {
            using var response = await SendPortalAsync(
                "stb", "get_profile", mac, token, tokenAsBearer: true, cancellationToken: cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        private async Task<HttpResponseMessage> SendPortalAsync(
            string type,
            string action,
            string? mac,
            string? token,
            string? extraQuery = null,
            bool tokenAsBearer = false,
            string remote = "203.0.113.5",
            string? userAgent = "Mozilla/5.0 (MAG254)",
            CancellationToken cancellationToken = default)
        {
            var query = $"type={type}&action={action}";

            if (mac is not null)
            {
                query += "&mac=" + Uri.EscapeDataString(mac);
            }

            if (!string.IsNullOrEmpty(extraQuery))
            {
                query += "&" + extraQuery;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, "/portal?" + query);
            request.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, remote);

            if (userAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            if (token is not null && tokenAsBearer)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            }

            return await Client.SendAsync(request, cancellationToken);
        }
    }
}
