using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// Concurrency regressions for portal writes: concurrent device settings creation for a new
    /// MAC merges atomically, and concurrent favorite add/replace calls stay idempotent without
    /// unique-violation 500s.
    /// </summary>
    public sealed class PortalConcurrencyIntegrationTests : PortalIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:61";

        public PortalConcurrencyIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ConcurrentDeviceSettingsOnNewMacMergeWithout500()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            var volumeTask = SendPortalAsync(
                "stb", "set_volume", Mac, token, "vol=70", tokenAsBearer: true, cancellationToken: ct);
            var localeTask = SendPortalAsync(
                "stb", "set_locale", Mac, token, "locale=de_DE.utf8", tokenAsBearer: true, cancellationToken: ct);

            var responses = await Task.WhenAll(volumeTask, localeTask);

            try
            {
                foreach (var response in responses)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.True((await PortalJsAsync(response, ct)).GetBoolean());
                }
            }
            finally
            {
                foreach (var response in responses)
                {
                    response.Dispose();
                }
            }

            using var settings = await SendPortalAsync(
                "stb", "get_settings_profile", Mac, token, tokenAsBearer: true, cancellationToken: ct);
            var js = await PortalJsAsync(settings, ct);
            Assert.Equal(70, js.GetProperty("volume").GetInt32());
            Assert.Equal("de_DE.utf8", js.GetProperty("locale").GetString());
        }

        [Fact]
        public async Task ConcurrentFavoriteAddAndReplaceAreIdempotentWithout500()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var videoCategory = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(videoCategory, "Alpha");
            var vodCategory = await CreateCategoryAsync(ContentType.VideoOnDemand, "Movies");
            var vod = await CreateVodAsync(vodCategory, "Movie");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, stream);
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vod);
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            async Task AssertBothSucceedAsync(string queryA, string action)
            {
                var first = SendPortalAsync(
                    "vod", action, Mac, token, queryA, tokenAsBearer: true, cancellationToken: ct);
                var second = SendPortalAsync(
                    "vod", action, Mac, token, queryA, tokenAsBearer: true, cancellationToken: ct);

                var responses = await Task.WhenAll(first, second);

                try
                {
                    foreach (var response in responses)
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                        Assert.True((await PortalJsAsync(response, ct)).GetBoolean());
                    }
                }
                finally
                {
                    foreach (var response in responses)
                    {
                        response.Dispose();
                    }
                }
            }

            // Concurrent VOD add of the same id: both succeed and one row exists.
            await AssertBothSucceedAsync("video_id=" + vod, "set_fav");

            using (var favVod = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favVod, ct);
                Assert.Equal(1, js.GetProperty("total_items").GetInt32());
                Assert.Equal("Movie", Assert.Single(js.GetProperty("data").EnumerateArray()).GetProperty("name").GetString());
            }

            // Concurrent ITV replace with the same list: both succeed without a unique violation.
            var tasks = new[]
            {
                SendPortalAsync("itv", "set_fav", Mac, token, "fav_ch=" + stream, tokenAsBearer: true, cancellationToken: ct),
                SendPortalAsync("itv", "set_fav", Mac, token, "fav_ch=" + stream, tokenAsBearer: true, cancellationToken: ct)
            };
            var responses = await Task.WhenAll(tasks);

            try
            {
                foreach (var response in responses)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.True((await PortalJsAsync(response, ct)).GetBoolean());
                }
            }
            finally
            {
                foreach (var response in responses)
                {
                    response.Dispose();
                }
            }

            using (var favIds = await SendPortalAsync(
                "itv", "get_fav_ids", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favIds, ct);
                Assert.Equal([stream.ToString()], js.EnumerateArray().Select(item => item.GetString()).ToArray());
            }
        }
    }
}
