using System.Text.Json;
using Fluxy.Application.PlayerApi.Utils;
using Fluxy.Core.PlayerApi.ReadModels;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// Exact snake_case wire contracts of every Player API read model: all declared keys present,
    /// nulls and empty arrays preserved, UUID/timestamp/date formats, and no admin/source/secret
    /// keys.
    /// </summary>
    public sealed class PlayerApiJsonTests
    {
        [Fact]
        public void BaseInfoHasExactSnakeCaseKeysAndFormats()
        {
            var body = new PlayerApiBaseInfo
            {
                Server = new PlayerApiServerInfo
                {
                    Name = "Fluxy Streaming panel",
                    Host = "10.0.0.1",
                    Port = 5159,
                    Timezone = "Europe/Berlin"
                },
                Subscription = new PlayerApiSubscriptionInfo
                {
                    PlaylistId = "0123456789abcdef0123456789abcdef",
                    TariffPlan = "Standard",
                    Status = "active",
                    ExpirationDate = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    IsTrial = false,
                    MaxConnections = 2,
                    ActiveConnections = 0,
                    AllowedOutputFormats = ["ts", "hls"]
                }
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(root, ["server", "subscription"]);
            var server = root.GetProperty("server");
            AssertKeys(server, ["name", "host", "port", "timezone"]);
            Assert.Equal(5159, server.GetProperty("port").GetInt32());

            var subscription = root.GetProperty("subscription");
            AssertKeys(
                subscription,
                [
                    "playlist_id",
                    "tariff_plan",
                    "status",
                    "expiration_date",
                    "is_trial",
                    "max_connections",
                    "active_connections",
                    "allowed_output_formats"
                ]);
            Assert.Equal("active", subscription.GetProperty("status").GetString());
            Assert.Equal(
                "2027-01-01T00:00:00+00:00",
                subscription.GetProperty("expiration_date").GetString());
            Assert.Equal(
                ["ts", "hls"],
                subscription.GetProperty("allowed_output_formats")
                    .EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
        }

        [Fact]
        public void PageHasExactKeysAndEmptyItemsPreserved()
        {
            var body = new PlayerApiPage<PlayerApiCategoryItem>
            {
                Items = [],
                Page = 1,
                Limit = 50,
                Total = 0
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(root, ["items", "page", "limit", "total"]);
            Assert.Equal(JsonValueKind.Array, root.GetProperty("items").ValueKind);
            Assert.Equal(0, root.GetProperty("items").GetArrayLength());
        }

        [Fact]
        public void VideoStreamItemHasExactKeysAndNullEpg()
        {
            var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
            var createdAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var body = new PlayerApiVideoStreamItem
            {
                Id = id,
                Name = "News",
                Logo = null,
                EpgChannelId = null,
                CategoryId = id,
                HasArchive = true,
                ArchiveDays = 7,
                CreatedAt = createdAt,
                StreamType = "permanent",
                HlsCapable = true
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(
                root,
                [
                    "id",
                    "name",
                    "logo",
                    "epg_channel_id",
                    "category_id",
                    "has_archive",
                    "archive_days",
                    "created_at",
                    "stream_type",
                    "hls_capable"
                ]);
            Assert.Equal("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", root.GetProperty("id").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("logo").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("epg_channel_id").ValueKind);
            Assert.True(root.GetProperty("has_archive").GetBoolean());
            Assert.Equal(7, root.GetProperty("archive_days").GetInt32());
            Assert.Equal("2026-12-30T12:00:00+00:00", root.GetProperty("created_at").GetString());
            Assert.Equal("permanent", root.GetProperty("stream_type").GetString());
            Assert.True(root.GetProperty("hls_capable").GetBoolean());
        }

        [Fact]
        public void AudioStreamAndCategoryItemsHaveExactKeys()
        {
            var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var createdAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

            using var audio = JsonDocument.Parse(PlayerApiJson.Serialize(new PlayerApiAudioStreamItem
            {
                Id = id,
                Name = "Jazz",
                Logo = "http://example.test/logo.png",
                CategoryId = id,
                CreatedAt = createdAt
            }));
            AssertKeys(audio.RootElement, ["id", "name", "logo", "category_id", "created_at"]);

            using var category = JsonDocument.Parse(PlayerApiJson.Serialize(new PlayerApiCategoryItem
            {
                Id = id,
                Name = "Music"
            }));
            AssertKeys(category.RootElement, ["id", "name"]);
        }

        [Fact]
        public void VodAndSeriesListItemsHaveExactKeys()
        {
            var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var createdAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

            using var vod = JsonDocument.Parse(PlayerApiJson.Serialize(new PlayerApiVodListItem
            {
                Id = id,
                Name = "Film",
                CategoryId = id,
                CoverImageUrl = null,
                Rating = 7.5m,
                CreatedAt = createdAt
            }));
            AssertKeys(vod.RootElement, ["id", "name", "category_id", "cover_image_url", "rating", "created_at"]);
            Assert.Equal(7.5m, vod.RootElement.GetProperty("rating").GetDecimal());
            Assert.Equal(JsonValueKind.Null, vod.RootElement.GetProperty("cover_image_url").ValueKind);

            using var series = JsonDocument.Parse(PlayerApiJson.Serialize(new PlayerApiSeriesListItem
            {
                Id = id,
                Name = "Show",
                CategoryId = id,
                CoverImageUrl = "poster",
                Rating = null,
                CreatedAt = createdAt
            }));
            AssertKeys(series.RootElement, ["id", "name", "category_id", "cover_image_url", "rating", "created_at"]);
            Assert.Equal(JsonValueKind.Null, series.RootElement.GetProperty("rating").ValueKind);
        }

        [Fact]
        public void VodInfoHasExactKeysAndPreservesNulls()
        {
            var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var createdAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var body = new PlayerApiVodInfo
            {
                Id = id,
                Name = "Film",
                CategoryId = id,
                Genres = ["Drama"],
                CoverImageUrl = null,
                Rating = 7.5m,
                ImdbId = null,
                BackdropUrl = null,
                Description = null,
                Cast = ["Actor"],
                Director = null,
                ReleaseDate = new DateOnly(2020, 1, 31),
                Country = null,
                CreatedAt = createdAt
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(
                root,
                [
                    "id",
                    "name",
                    "category_id",
                    "genres",
                    "cover_image_url",
                    "rating",
                    "imdb_id",
                    "backdrop_url",
                    "description",
                    "cast",
                    "director",
                    "release_date",
                    "country",
                    "created_at"
                ]);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("imdb_id").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("country").ValueKind);
            Assert.Equal("2020-01-31", root.GetProperty("release_date").GetString());
            Assert.Equal(1, root.GetProperty("genres").GetArrayLength());
            Assert.Equal(1, root.GetProperty("cast").GetArrayLength());
        }

        [Fact]
        public void SeriesInfoAndEpisodesHaveExactKeys()
        {
            var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var createdAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var body = new PlayerApiSeriesInfo
            {
                Id = id,
                Name = "Show",
                CategoryId = id,
                Genres = ["Drama"],
                CoverImageUrl = null,
                Rating = 8.1m,
                ImdbId = null,
                BackdropUrl = null,
                Description = null,
                Cast = ["Actor"],
                Director = null,
                ReleaseDate = new DateOnly(2020, 1, 31),
                Country = "US",
                Episodes =
                [
                    new PlayerApiEpisodeItem
                    {
                        Id = id,
                        Season = 1,
                        Episode = 1,
                        Name = null,
                        ImdbId = null,
                        ImageUrl = null,
                        Description = null,
                        ReleaseDate = new DateOnly(2020, 2, 1),
                        Rating = 8.0m
                    }
                ],
                CreatedAt = createdAt
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(
                root,
                [
                    "id",
                    "name",
                    "category_id",
                    "genres",
                    "cover_image_url",
                    "rating",
                    "imdb_id",
                    "backdrop_url",
                    "description",
                    "cast",
                    "director",
                    "release_date",
                    "country",
                    "episodes",
                    "created_at"
                ]);
            Assert.Equal("US", root.GetProperty("country").GetString());

            var episode = Assert.Single(root.GetProperty("episodes").EnumerateArray());
            AssertKeys(
                episode,
                [
                    "id",
                    "season",
                    "episode",
                    "name",
                    "imdb_id",
                    "image_url",
                    "description",
                    "release_date",
                    "rating"
                ]);
            Assert.Equal(1, episode.GetProperty("season").GetInt32());
            Assert.Equal(1, episode.GetProperty("episode").GetInt32());
            Assert.Equal("2020-02-01", episode.GetProperty("release_date").GetString());
        }

        [Fact]
        public void ProgrammeHasExactCanonicalKeys()
        {
            var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
            var body = new PlayerApiProgrammeItem
            {
                Id = id,
                ChannelId = "raw-key",
                EpgChannelId = "epg-0123456789abcdef0123456789abcdef",
                Title = "News",
                Lang = null,
                StartDate = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero),
                EndDate = new DateTimeOffset(2026, 12, 30, 13, 0, 0, TimeSpan.Zero),
                Description = null,
                ChannelHasArchive = true
            };

            using var document = JsonDocument.Parse(PlayerApiJson.Serialize(body));
            var root = document.RootElement;

            AssertKeys(
                root,
                [
                    "id",
                    "channel_id",
                    "epg_channel_id",
                    "title",
                    "lang",
                    "start_date",
                    "end_date",
                    "description",
                    "channel_has_archive"
                ]);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("lang").ValueKind);
            Assert.True(root.GetProperty("channel_has_archive").GetBoolean());
            Assert.Equal("2026-12-30T12:00:00+00:00", root.GetProperty("start_date").GetString());
        }

        [Fact]
        public void NoReadModelCarriesForbiddenAdminSourceOrSecretKeys()
        {
            var forbidden = new HashSet<string>(StringComparer.Ordinal)
            {
                "source",
                "sources",
                "files",
                "active_source",
                "restream_user_agent",
                "restream_proxy",
                "restream_cookies",
                "restream_headers",
                "transcoding_profile_id",
                "transcoding_server_id",
                "archive_server_id",
                "enigma2_sid",
                "delay_minutes",
                "subtitle_url",
                "owner_id",
                "user_id",
                "reseller_id",
                "creator_username",
                "username",
                "recaptcha_secret_key",
                "smtp_password"
            };

            var id = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var models = new object[]
            {
                SampleVodInfo(id, now),
                SampleSeriesInfo(id, now),
                SampleVideoListItem(id, now),
                SampleProgramme(id, now)
            };

            foreach (var model in models)
            {
                using var document = JsonDocument.Parse(PlayerApiJson.Serialize(model));
                AssertNoKeys(document.RootElement, forbidden);
            }
        }

        private static PlayerApiVodInfo SampleVodInfo(Guid id, DateTimeOffset now) => new()
        {
            Id = id,
            Name = "Film",
            CategoryId = id,
            Genres = [],
            CoverImageUrl = null,
            Rating = null,
            ImdbId = null,
            BackdropUrl = null,
            Description = null,
            Cast = [],
            Director = null,
            ReleaseDate = null,
            Country = null,
            CreatedAt = now
        };

        private static PlayerApiSeriesInfo SampleSeriesInfo(Guid id, DateTimeOffset now) => new()
        {
            Id = id,
            Name = "Show",
            CategoryId = id,
            Genres = [],
            CoverImageUrl = null,
            Rating = null,
            ImdbId = null,
            BackdropUrl = null,
            Description = null,
            Cast = [],
            Director = null,
            ReleaseDate = null,
            Country = null,
            Episodes =
            [
                new PlayerApiEpisodeItem
                {
                    Id = id,
                    Season = 1,
                    Episode = 1,
                    Name = null,
                    ImdbId = null,
                    ImageUrl = null,
                    Description = null,
                    ReleaseDate = null,
                    Rating = null
                }
            ],
            CreatedAt = now
        };

        private static PlayerApiVideoStreamItem SampleVideoListItem(Guid id, DateTimeOffset now) => new()
        {
            Id = id,
            Name = "News",
            Logo = null,
            EpgChannelId = null,
            CategoryId = id,
            HasArchive = false,
            ArchiveDays = 0,
            CreatedAt = now,
            StreamType = "permanent",
            HlsCapable = false
        };

        private static PlayerApiProgrammeItem SampleProgramme(Guid id, DateTimeOffset now) => new()
        {
            Id = id,
            ChannelId = "key",
            EpgChannelId = "epg-x",
            Title = "News",
            Lang = null,
            StartDate = now,
            EndDate = now.AddHours(1),
            Description = null,
            ChannelHasArchive = false
        };

        private static void AssertKeys(JsonElement element, string[] expected)
        {
            var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
            Assert.Equal(expected, actual);
        }

        private static void AssertNoKeys(JsonElement element, HashSet<string> forbidden)
        {
            if (element.ValueKind is JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    Assert.DoesNotContain(property.Name, forbidden);
                    AssertNoKeys(property.Value, forbidden);
                }
            }
            else if (element.ValueKind is JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    AssertNoKeys(item, forbidden);
                }
            }
        }
    }
}
