using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// ITV/VOD/series catalog actions, EPG windows and favorites over the real HTTP pipeline.
    /// </summary>
    public sealed class PortalCatalogIntegrationTests : PortalIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:11";
        private const string OtherMac = "AA:BB:CC:DD:EE:12";

        public PortalCatalogIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ItvCategoriesChannelsListFiltersAndFavoritesAreContractShaped()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var otherBouquet = await CreateBouquetAsync("Other");
            var news = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var sports = await CreateCategoryAsync(ContentType.VideoStream, "Sports");
            var alpha = await CreateVideoStreamAsync(news, "Alpha", logoUrl: "http://logo.test/alpha.png", archiveDays: 2);
            var zulu = await CreateVideoStreamAsync(news, "Zulu");
            var beta = await CreateVideoStreamAsync(sports, "Beta");
            var disabled = await CreateVideoStreamAsync(sports, "Disabled", status: VideoStreamStatus.Stopped);
            var hidden = await CreateVideoStreamAsync(news, "Hidden");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, alpha, zulu, beta, disabled);
            await SetBouquetContentAsync(otherBouquet, ContentType.VideoStream, hidden);

            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var genres = await SendPortalAsync("itv", "get_genres", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(genres, ct);
                Assert.Equal(["News", "Sports"], js.EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToArray());
                var first = js.EnumerateArray().First();
                Assert.Equal(news.ToString(), first.GetProperty("id").GetString());
                Assert.Equal(news.ToString(), first.GetProperty("alias").GetString());
            }

            using (var channels = await SendPortalAsync("itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var text = await channels.Content.ReadAsStringAsync(ct);
                Assert.DoesNotContain("SENTINEL", text, StringComparison.Ordinal);
                using var document = JsonDocument.Parse(text);
                var data = document.RootElement.GetProperty("js").GetProperty("data").EnumerateArray().ToList();
                Assert.Equal(["Alpha", "Zulu", "Beta"], data.Select(x => x.GetProperty("name").GetString()).ToArray());
                Assert.Equal([1, 2, 3], data.Select(x => x.GetProperty("number").GetInt32()).ToArray());

                var first = data[0];
                Assert.Equal(alpha.ToString(), first.GetProperty("id").GetString());
                Assert.Equal($"http://localhost/ch/{alpha:D}", first.GetProperty("cmd").GetString());
                Assert.Equal("http://logo.test/alpha.png", first.GetProperty("logo").GetString());
                Assert.Equal(news.ToString(), first.GetProperty("tv_genre_id").GetString());
                Assert.Equal(1, first.GetProperty("archive").GetInt32());
                Assert.Equal(2, first.GetProperty("tv_archive_duration").GetInt32());
                Assert.Equal(1, first.GetProperty("hd").GetInt32());
                Assert.Equal(0, first.GetProperty("censored").GetInt32());
                Assert.Equal(0, first.GetProperty("locked").GetInt32());
                Assert.Equal(0, first.GetProperty("fav").GetInt32());
                Assert.Equal(string.Empty, first.GetProperty("cur_playing").GetString());
                Assert.Equal(string.Empty, data[1].GetProperty("logo").GetString());
                Assert.Equal(0, data[1].GetProperty("archive").GetInt32());
            }

            using (var ordered = await SendPortalAsync(
                "itv", "get_ordered_list", Mac, token, "genre=" + sports, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(ordered, ct);
                Assert.Equal(1, js.GetProperty("total_items").GetInt32());
                Assert.Equal(1, js.GetProperty("cur_page").GetInt32());
                Assert.Equal(0, js.GetProperty("selected_item").GetInt32());
                var item = Assert.Single(js.GetProperty("data").EnumerateArray());
                Assert.Equal("Beta", item.GetProperty("name").GetString());
                Assert.Equal(3, item.GetProperty("number").GetInt32());
            }

            using (var search = await SendPortalAsync(
                "itv", "get_ordered_list", Mac, token, "search=alp", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(search, ct);
                Assert.Equal("Alpha", Assert.Single(js.GetProperty("data").EnumerateArray()).GetProperty("name").GetString());
            }

            using (var pageTwo = await SendPortalAsync(
                "itv", "get_ordered_list", Mac, token, "p=2", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(pageTwo, ct);
                Assert.Equal(3, js.GetProperty("total_items").GetInt32());
                Assert.Equal(2, js.GetProperty("cur_page").GetInt32());
                Assert.Empty(js.GetProperty("data").EnumerateArray());
            }

            using (var badGenre = await SendPortalAsync(
                "itv", "get_ordered_list", Mac, token, "genre=" + Guid.NewGuid(), tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(badGenre, ct);
                Assert.Equal(0, js.GetProperty("total_items").GetInt32());
                Assert.Empty(js.GetProperty("data").EnumerateArray());
            }

            // Favorites replace the ITV list with visible running ids only.
            using (var setFav = await SendPortalAsync(
                "itv",
                "set_fav",
                Mac,
                token,
                "fav_ch=" + $"{alpha},{hidden},not-a-guid,{alpha}",
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(setFav, ct)).GetBoolean());
            }

            using (var favIds = await SendPortalAsync("itv", "get_fav_ids", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favIds, ct);
                Assert.Equal([alpha.ToString()], js.EnumerateArray().Select(x => x.GetString()).ToArray());
            }

            using (var favChannels = await SendPortalAsync(
                "itv", "get_all_fav_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favChannels, ct);
                var item = Assert.Single(js.GetProperty("data").EnumerateArray());
                Assert.Equal("Alpha", item.GetProperty("name").GetString());
                Assert.Equal(1, item.GetProperty("fav").GetInt32());
            }

            using (var favList = await SendPortalAsync(
                "itv", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favList, ct);
                Assert.Equal(1, js.GetProperty("total_items").GetInt32());
                Assert.Equal("Alpha", Assert.Single(js.GetProperty("data").EnumerateArray()).GetProperty("name").GetString());
            }

            // Another MAC has no favorites.
            await SeedPortalSubscriptionAsync(OtherMac, NewPlaylistId(), [otherBouquet]);
            var (otherToken, _) = await HandshakeAsync(OtherMac);
            await ProfileAsync(OtherMac, otherToken, tokenAsBearer: true);

            using (var otherFav = await SendPortalAsync(
                "itv", "get_fav_ids", OtherMac, otherToken, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Empty((await PortalJsAsync(otherFav, ct)).EnumerateArray());
            }
        }

        [Fact]
        public async Task EpgShortAndFullWindowsFollowParityAndReturnEmptyWhenAbsent()
        {
            var ct = TestContext.Current.CancellationToken;
            var now = Fixture.Clock.GetUtcNow();
            var bouquet = await CreateBouquetAsync("Main");
            var category = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var source = await CreateEpgSourceAsync("Guide");
            var channel = await CreateVideoStreamAsync(
                category,
                "Guided",
                epgSourceId: source,
                epgChannelKey: "chan-1",
                archiveDays: 3);
            var plain = await CreateVideoStreamAsync(category, "Plain");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, channel, plain);

            await ReplaceProgrammesAsync(
                source,
                [
                    Programme(source, "chan-1", "Previous", now.AddHours(-2), now.AddHours(-1), "prev desc"),
                    Programme(source, "chan-1", "Current", now.AddHours(-1), now.AddHours(1), "current desc"),
                    Programme(source, "chan-1", "Next One", now.AddHours(1), now.AddHours(2)),
                    Programme(source, "chan-1", "Next Two", now.AddHours(2), now.AddHours(3)),
                    Programme(source, "chan-1", "Far Away", now.AddHours(120), now.AddHours(121))
                ],
                now);

            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var shortEpg = await SendPortalAsync(
                "itv", "get_short_epg", Mac, token, "ch_id=" + $"{channel}&size=2", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(shortEpg, ct);
                var items = js.EnumerateArray().ToList();
                Assert.Equal(["Previous", "Current", "Next One", "Next Two"], items.Select(x => x.GetProperty("name").GetString()).ToArray());
                var current = items[1];
                Assert.Equal(channel.ToString(), current.GetProperty("ch_id").GetString());
                Assert.Equal("current desc", current.GetProperty("descr").GetString());
                Assert.Equal(now.AddHours(-1).ToUnixTimeSeconds(), current.GetProperty("start_timestamp").GetInt64());
                Assert.Equal(now.AddHours(1).ToUnixTimeSeconds(), current.GetProperty("stop_timestamp").GetInt64());
                Assert.Equal(7200, current.GetProperty("duration").GetInt64());
                var zone = TimeZoneInfo.FindSystemTimeZoneById(ApplicationSettingsDefaults.DefaultTimeZone);
                Assert.Equal(
                    TimeZoneInfo.ConvertTime(now.AddHours(-1), zone).ToString("HH:mm"),
                    current.GetProperty("t_time").GetString());
                Assert.Equal(
                    TimeZoneInfo.ConvertTime(now.AddHours(1), zone).ToString("HH:mm"),
                    current.GetProperty("t_time_to").GetString());
                Assert.Equal(
                    TimeZoneInfo.ConvertTime(now.AddHours(-1), zone).ToString("yyyy-MM-dd"),
                    current.GetProperty("on_date").GetString());
                Assert.Equal(1, current.GetProperty("mark_archive").GetInt32());
                Assert.Equal(0, current.GetProperty("mark_rec").GetInt32());
                Assert.True(Guid.TryParse(current.GetProperty("id").GetString(), out _));
            }

            using (var fullEpg = await SendPortalAsync(
                "itv", "get_epg_info", Mac, token, "ch_id=" + $"{channel}&period=3", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(fullEpg, ct);
                Assert.Equal(["Current", "Next One", "Next Two"], js.EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray());
                Assert.Equal(1, js.EnumerateArray().First().GetProperty("mark_archive").GetInt32());
            }

            using (var noEpg = await SendPortalAsync(
                "itv", "get_short_epg", Mac, token, "ch_id=" + plain, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Empty((await PortalJsAsync(noEpg, ct)).EnumerateArray());
            }

            using (var noEpgInfo = await SendPortalAsync(
                "itv", "get_epg_info", Mac, token, "ch_id=" + plain, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Empty((await PortalJsAsync(noEpgInfo, ct)).EnumerateArray());
            }

            using (var foreign = await SendPortalAsync(
                "itv", "get_short_epg", Mac, token, "ch_id=" + Guid.NewGuid(), tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Empty((await PortalJsAsync(foreign, ct)).EnumerateArray());
            }
        }

        [Fact]
        public async Task VodAndSeriesCatalogsFiltersFavoritesAndEpisodesWork()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var otherBouquet = await CreateBouquetAsync("Other");
            var movies = await CreateCategoryAsync(ContentType.VideoOnDemand, "Movies");
            var emptyCategory = await CreateCategoryAsync(ContentType.VideoOnDemand, "Empty");
            var shows = await CreateCategoryAsync(ContentType.Series, "Shows");

            var alpha = await CreateVodAsync(
                movies,
                "Alpha",
                posterUrl: "http://poster.test/a.jpg",
                backdropUrl: "http://backdrop.test/a.jpg",
                plot: "A plot",
                genres: ["Action", "Drama"],
                releaseDate: new DateOnly(2020, 5, 1),
                rating: 8.5m);
            // Deterministic "added" order: Alpha is older, Zed is newer by one step of the frozen clock.
            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            var zed = await CreateVodAsync(
                movies,
                "Zed",
                genres: ["Comedy"],
                releaseDate: new DateOnly(2021, 3, 1),
                rating: 6m);
            var disabledVod = await CreateVodAsync(movies, "Disabled", status: VodStatus.Inactive);
            var hiddenVod = await CreateVodAsync(movies, "Hidden");
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, alpha, zed, disabledVod);
            await SetBouquetContentAsync(otherBouquet, ContentType.VideoOnDemand, hiddenVod);

            var seriesOne = await CreateSeriesAsync(
                shows,
                "Show One",
                posterUrl: "http://poster.test/s.jpg",
                plot: "Series plot",
                genres: ["Drama"],
                releaseDate: new DateOnly(2022, 1, 1),
                rating: 7.5m);
            var disabledSeries = await CreateSeriesAsync(shows, "Disabled Show", status: SeriesStatus.Inactive);
            await CreateEpisodeAsync(seriesOne, 1, 2, "Episode 2", imageUrl: "http://img.test/e2.jpg", plot: "e2 plot", releaseDate: new DateOnly(2022, 1, 2), rating: 7m);
            await CreateEpisodeAsync(seriesOne, 1, 1, "Episode 1", imageUrl: "http://img.test/e1.jpg");
            await CreateEpisodeAsync(seriesOne, 2, 1, "Episode 3");
            await CreateEpisodeAsync(seriesOne, 2, 2, "Disabled Episode", status: EpisodeStatus.Inactive);
            await SetBouquetContentAsync(bouquet, ContentType.Series, seriesOne, disabledSeries);

            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var categories = await SendPortalAsync(
                "vod", "get_categories", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(categories, ct);
                // ShowAllCategories defaults to true, so the empty category is listed too.
                Assert.Equal(["Empty", "Movies"], js.EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToArray());
            }

            using (var seriesCategories = await SendPortalAsync(
                "series", "get_categories", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(seriesCategories, ct);
                Assert.Equal(["Shows"], js.EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToArray());
            }

            using (var list = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "sortby=name", tokenAsBearer: true, cancellationToken: ct))
            {
                var text = await list.Content.ReadAsStringAsync(ct);
                Assert.DoesNotContain("SENTINEL", text, StringComparison.Ordinal);
                using var document = JsonDocument.Parse(text);
                var js = document.RootElement.GetProperty("js");
                Assert.Equal(2, js.GetProperty("total_items").GetInt32());
                var items = js.GetProperty("data").EnumerateArray().ToList();
                Assert.Equal(["Alpha", "Zed"], items.Select(x => x.GetProperty("name").GetString()).ToArray());

                var first = items[0];
                Assert.Equal(alpha.ToString(), first.GetProperty("id").GetString());
                Assert.Equal($"http://localhost/vod/{alpha:D}", first.GetProperty("cmd").GetString());
                Assert.Equal(2020, first.GetProperty("year").GetInt32());
                Assert.Equal("Action, Drama", first.GetProperty("genres_str").GetString());
                Assert.Equal(8.5m, first.GetProperty("rating").GetDecimal());
                Assert.Equal(8.5m, first.GetProperty("rating_imdb").GetDecimal());
                Assert.Equal(string.Empty, first.GetProperty("time").GetString());
                Assert.Equal("A plot", first.GetProperty("description").GetString());
                Assert.Equal("http://backdrop.test/a.jpg", first.GetProperty("screenshot_uri").GetString());
                Assert.Equal("http://poster.test/a.jpg", first.GetProperty("cover").GetString());
                Assert.Equal(0, first.GetProperty("fav").GetInt32());
                Assert.Equal(1, first.GetProperty("is_movie").GetInt32());
                Assert.Equal(1, first.GetProperty("hd").GetInt32());
                Assert.Equal(1, first.GetProperty("sd").GetInt32());
            }

            using (var byAdded = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(byAdded, ct);
                Assert.Equal(["Zed", "Alpha"], js.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray());
            }

            using (var byRating = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "sortby=rating", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(byRating, ct);
                Assert.Equal(["Alpha", "Zed"], js.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray());
            }

            using (var byYear = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "sortby=year", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(byYear, ct);
                Assert.Equal(["Zed", "Alpha"], js.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray());
            }

            foreach (var (query, expected) in new[]
            {
                ("genre=Action", "Alpha"),
                ("years=2020", "Alpha"),
                ("abc=A", "Alpha"),
                ("search=ze", "Zed"),
                ("category=" + movies, "Zed,Alpha")
            })
            {
                using var filtered = await SendPortalAsync(
                    "vod", "get_ordered_list", Mac, token, query, tokenAsBearer: true, cancellationToken: ct);
                using var document = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync(ct));
                var names = document.RootElement.GetProperty("js").GetProperty("data").EnumerateArray()
                    .Select(x => x.GetProperty("name").GetString())
                    .ToArray();
                Assert.Equal(expected.Split(','), names);
            }

            using (var foreignCategory = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "category=" + Guid.NewGuid(), tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(foreignCategory, ct);
                Assert.Equal(0, js.GetProperty("total_items").GetInt32());
                Assert.Empty(js.GetProperty("data").EnumerateArray());
            }

            // Favorites add/remove for VOD and series; hidden ids are ignored.
            using (var setFav = await SendPortalAsync(
                "vod", "set_fav", Mac, token, "video_id=" + alpha, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(setFav, ct)).GetBoolean());
            }

            using (var hiddenFav = await SendPortalAsync(
                "vod", "set_fav", Mac, token, "video_id=" + hiddenVod, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(hiddenFav, ct)).GetBoolean());
            }

            using (var favList = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favList, ct);
                var item = Assert.Single(js.GetProperty("data").EnumerateArray());
                Assert.Equal("Alpha", item.GetProperty("name").GetString());
                Assert.Equal(1, item.GetProperty("fav").GetInt32());
            }

            using (var delFav = await SendPortalAsync(
                "vod", "del_fav", Mac, token, "video_id=" + alpha, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(delFav, ct)).GetBoolean());
            }

            using (var emptyFav = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(0, (await PortalJsAsync(emptyFav, ct)).GetProperty("total_items").GetInt32());
            }

            using (var abc = await SendPortalAsync("vod", "get_abc", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(abc, ct);
                Assert.Equal(["A", "Z"], js.EnumerateArray().Select(x => x.GetProperty("id").GetString()).ToArray());
            }

            using (var years = await SendPortalAsync("vod", "get_years", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(years, ct);
                Assert.Equal(["2021", "2020"], js.EnumerateArray().Select(x => x.GetProperty("id").GetString()).ToArray());
            }

            using (var genres = await SendPortalAsync("vod", "get_genres_by_category_alias", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(genres, ct);
                Assert.Equal(["Action", "Comedy", "Drama"], js.EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToArray());
            }

            // Series list and episode drill-down.
            using (var seriesList = await SendPortalAsync(
                "series", "get_ordered_list", Mac, token, "sortby=name", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(seriesList, ct);
                var item = Assert.Single(js.GetProperty("data").EnumerateArray());
                Assert.Equal("Show One", item.GetProperty("name").GetString());
                Assert.Equal("Series plot", item.GetProperty("description").GetString());
                Assert.Equal("http://poster.test/s.jpg", item.GetProperty("cover").GetString());
                Assert.Equal(0, item.GetProperty("fav").GetInt32());
            }

            using (var episodes = await SendPortalAsync(
                "series", "get_episodes", Mac, token, "series_id=" + seriesOne, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(episodes, ct);
                var items = js.EnumerateArray().ToList();
                Assert.Equal(["Episode 1", "Episode 2", "Episode 3"], items.Select(x => x.GetProperty("name").GetString()).ToArray());
                var first = items[0];
                Assert.Equal(seriesOne.ToString(), first.GetProperty("series").GetString());
                Assert.Equal(1, first.GetProperty("season_number").GetInt32());
                Assert.Equal(1, first.GetProperty("episode_number").GetInt32());
                Assert.Equal($"http://localhost/episode/{GuidOf(first, "id")}", first.GetProperty("cmd").GetString());
                Assert.Equal(1, first.GetProperty("is_file").GetInt32());
                Assert.Equal(1, first.GetProperty("has_files").GetInt32());
            }

            using (var seasonTwo = await SendPortalAsync(
                "series", "get_episodes", Mac, token, $"series_id={seriesOne}&season_id=2", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(seasonTwo, ct);
                Assert.Equal(["Episode 3"], js.EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray());
            }

            using (var drilldown = await SendPortalAsync(
                "series", "get_ordered_list", Mac, token, "movie_id=" + seriesOne, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(drilldown, ct);
                Assert.Equal(3, js.GetProperty("total_items").GetInt32());
                Assert.Equal(3, js.GetProperty("data").GetArrayLength());
            }

            using (var foreignSeries = await SendPortalAsync(
                "series", "get_episodes", Mac, token, "series_id=" + disabledSeries, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Empty((await PortalJsAsync(foreignSeries, ct)).EnumerateArray());
            }

            // Series favorites flag series items and their episodes.
            using (var seriesFav = await SendPortalAsync(
                "series", "set_fav", Mac, token, "video_id=" + seriesOne, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(seriesFav, ct)).GetBoolean());
            }

            using (var favSeries = await SendPortalAsync(
                "series", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(favSeries, ct);
                Assert.Equal(1, Assert.Single(js.GetProperty("data").EnumerateArray()).GetProperty("fav").GetInt32());
            }

            using (var episodeFav = await SendPortalAsync(
                "series", "get_episodes", Mac, token, "series_id=" + seriesOne, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(episodeFav, ct);
                Assert.All(js.EnumerateArray(), item => Assert.Equal(1, item.GetProperty("fav").GetInt32()));
            }

            using (var delSeriesFav = await SendPortalAsync(
                "series", "del_fav", Mac, token, "video_id=" + seriesOne, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(delSeriesFav, ct)).GetBoolean());
            }

            // Removing a hidden/foreign VOD id is a no-op: the visible favorite stays saved.
            using (var setAlphaFav = await SendPortalAsync(
                "vod", "set_fav", Mac, token, "video_id=" + alpha, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(setAlphaFav, ct)).GetBoolean());
            }

            using (var delHiddenFav = await SendPortalAsync(
                "vod", "del_fav", Mac, token, "video_id=" + hiddenVod, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(delHiddenFav, ct)).GetBoolean());
            }

            using (var stillFav = await SendPortalAsync(
                "vod", "get_ordered_list", Mac, token, "fav=1", tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(stillFav, ct);
                Assert.Equal("Alpha", Assert.Single(js.GetProperty("data").EnumerateArray()).GetProperty("name").GetString());
            }

            using (var delAlphaFav = await SendPortalAsync(
                "vod", "del_fav", Mac, token, "video_id=" + alpha, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(delAlphaFav, ct)).GetBoolean());
            }

            // ShowAllCategories false hides the empty category.
            await SetMagSettingsAsync(("showAllCategories", false));
            using (var filteredCategories = await SendPortalAsync(
                "vod", "get_categories", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(filteredCategories, ct);
                Assert.Equal(["Movies"], js.EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToArray());
            }
        }
    }
}
