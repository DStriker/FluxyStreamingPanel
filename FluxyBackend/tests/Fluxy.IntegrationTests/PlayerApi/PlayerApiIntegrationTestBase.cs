using System.Text.Json;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Series.Commands;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Vod.Commands;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.PublicAccess;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.PlayerApi
{
    /// <summary>
    /// Shared helpers for the Player API integration suites: seeding bouquets, categories,
    /// active and disabled content, EPG rows and connection logs, and inspecting Redis.
    /// </summary>
    public abstract class PlayerApiIntegrationTestBase : PublicApiIntegrationTestBase
    {
        protected const string PlayerApiNotFoundBody =
            "{\"code\":\"player_api_not_found\",\"message\":\"There is no player API data for this request.\"}";

        protected const string Sentinel = "SENTINEL";

        protected PlayerApiIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected async Task<Guid> CreateBouquetAsync(string name)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await bouquets.AddAsync(new NewBouquet { Name = name }, 1, ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateCategoryAsync(ContentType type, string name, int sortOrder = 1)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var categories = scope.ServiceProvider.GetRequiredService<IContentCategoryRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await categories.AddAsync(
                new NewContentCategory { Name = name, Type = type },
                sortOrder,
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateVideoStreamAsync(
            Guid categoryId,
            string name,
            VideoStreamStatus status = VideoStreamStatus.Running,
            string? logoUrl = null,
            Guid? epgSourceId = null,
            string? epgChannelKey = null,
            int archiveDays = 0,
            VideoStreamType type = VideoStreamType.Permanent)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = type,
                    Status = status,
                    CategoryId = categoryId,
                    LogoUrl = logoUrl,
                    Enigma2Sid = "SENTINEL_ENIGMA2",
                    DelayMinutes = 5,
                    ArchiveDays = archiveDays,
                    EpgSourceId = epgSourceId,
                    EpgChannelKey = epgChannelKey,
                    RestreamUserAgent = "SENTINEL_UA",
                    RestreamProxy = "http://SENTINEL_PROXY.test",
                    RestreamCookies = "SENTINEL_COOKIES",
                    RestreamHeaders = "SENTINEL_HEADERS",
                    VodItems = [],
                    Sources = ["http://SENTINEL_SOURCE.test/video"],
                    Files = []
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateAudioStreamAsync(
            Guid categoryId,
            string name,
            AudioStreamStatus status = AudioStreamStatus.Running,
            string? logoUrl = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IAudioStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new AudioStreamWrite
                {
                    Name = name,
                    Type = AudioStreamType.OnDemand,
                    Status = status,
                    CategoryId = categoryId,
                    LogoUrl = logoUrl,
                    Enigma2Sid = "SENTINEL_ENIGMA2",
                    RestreamUserAgent = "SENTINEL_UA",
                    RestreamProxy = "http://SENTINEL_PROXY.test",
                    RestreamCookies = "SENTINEL_COOKIES",
                    RestreamHeaders = "SENTINEL_HEADERS",
                    Sources = ["http://SENTINEL_SOURCE.test/audio"]
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateVodAsync(
            Guid categoryId,
            string name,
            VodStatus status = VodStatus.Active,
            string? countryCode = null,
            string? imdbId = null,
            string? posterUrl = null,
            string? backdropUrl = null,
            string? plot = null,
            IReadOnlyList<string>? cast = null,
            string? director = null,
            IReadOnlyList<string>? genres = null,
            DateOnly? releaseDate = null,
            decimal? rating = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var videos = scope.ServiceProvider.GetRequiredService<IVodRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await videos.AddAsync(
                new VodItemWrite
                {
                    Name = name,
                    Status = status,
                    Type = VodType.Relay,
                    CategoryId = categoryId,
                    Source = "http://SENTINEL_SOURCE.test/vod",
                    SubtitleUrl = "http://SENTINEL_SUBTITLE.test/vod",
                    ImdbId = imdbId,
                    PosterUrl = posterUrl,
                    BackdropUrl = backdropUrl,
                    Plot = plot,
                    Cast = cast ?? [],
                    Director = director,
                    Genres = genres ?? [],
                    ReleaseDate = releaseDate,
                    Rating = rating,
                    CountryCode = countryCode
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateSeriesAsync(
            Guid categoryId,
            string name,
            SeriesStatus status = SeriesStatus.Active,
            string? countryCode = null,
            string? imdbId = null,
            string? posterUrl = null,
            string? backdropUrl = null,
            string? plot = null,
            IReadOnlyList<string>? cast = null,
            string? director = null,
            IReadOnlyList<string>? genres = null,
            DateOnly? releaseDate = null,
            decimal? rating = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var series = scope.ServiceProvider.GetRequiredService<ISeriesRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await series.AddAsync(
                new SeriesWrite
                {
                    Name = name,
                    Status = status,
                    CategoryId = categoryId,
                    ImdbId = imdbId,
                    PosterUrl = posterUrl,
                    BackdropUrl = backdropUrl,
                    Plot = plot,
                    Cast = cast ?? [],
                    Director = director,
                    Genres = genres ?? [],
                    ReleaseDate = releaseDate,
                    Rating = rating
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            if (countryCode is not null)
            {
                // Deliberate fixture: P1 adds the column and public projection only, with no admin
                // write field, so a test plants the stored value with plain SQL.
                await ExecuteSqlAsync(
                    "update series set country_code = @code where id = @id",
                    ct,
                    ("@code", countryCode),
                    ("@id", id));
            }

            return id;
        }

        protected async Task<Guid> CreateEpisodeAsync(
            Guid seriesId,
            int season,
            int episode,
            string? name,
            EpisodeStatus status = EpisodeStatus.Active,
            string? imdbId = null,
            string? imageUrl = null,
            string? plot = null,
            DateOnly? releaseDate = null,
            decimal? rating = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await episodes.AddAsync(
                new EpisodeWrite
                {
                    SeriesId = seriesId,
                    SeasonNumber = season,
                    EpisodeNumber = episode,
                    Name = name,
                    Source = "http://SENTINEL_SOURCE.test/episode",
                    Status = status,
                    Type = EpisodeType.Relay,
                    ImdbId = imdbId,
                    ImageUrl = imageUrl,
                    Plot = plot,
                    ReleaseDate = releaseDate,
                    Rating = rating
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task SetBouquetContentAsync(
            Guid bouquetId,
            ContentType type,
            params Guid[] contentIds)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await bouquets.SetContentAsync(bouquetId, type, contentIds, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }

        protected async Task<Guid> SeedSubscriptionWithBouquetsAsync(
            string playlistId,
            IReadOnlyList<Guid> bouquetIds,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            SubscriptionOutputFormat outputFormats = SubscriptionOutputFormat.MpegTs,
            Guid? tariffPlanId = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            bool isCountryLock = false,
            bool isIspLock = false,
            bool isStbLock = false,
            int? maxConnections = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var subscriptionId = await SeedSubscriptionAsync(
                scope.ServiceProvider,
                playlistId,
                ct,
                expireAt: expireAt,
                isCountryLock: isCountryLock,
                isIspLock: isIspLock,
                isStbLock: isStbLock,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist,
                tariffPlanId: tariffPlanId);

            var subscriptions = scope.ServiceProvider.GetRequiredService<ISubscriptionRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await subscriptions.ReplaceBouquetsAsync(subscriptionId, bouquetIds, ct);
            await unitOfWork.SaveChangesAsync(ct);

            await ExecuteSqlAsync(
                "update subscriptions set is_trial = @is_trial, max_connections = @max_connections, " +
                "output_formats = @output_formats where id = @id",
                ct,
                ("@is_trial", isTrial),
                ("@max_connections", (object?)maxConnections ?? DBNull.Value),
                ("@output_formats", (short)outputFormats),
                ("@id", subscriptionId));

            return subscriptionId;
        }

        protected async Task<Guid> CreatePlanAsync(
            string name,
            IReadOnlyList<Guid> bouquetIds,
            bool isTrial = false,
            bool outputMpegTs = true,
            bool outputHls = true,
            int maxConnections = 2,
            bool allowMultipleCountries = true,
            bool strictStbDeviceId = false)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var plans = scope.ServiceProvider.GetRequiredService<ITariffPlanRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await plans.AddAsync(
                new NewTariffPlan
                {
                    Name = name,
                    IsTrial = isTrial,
                    Cost = 0,
                    DurationValue = 1,
                    DurationUnit = TariffPlanDurationUnit.Months,
                    SupportsM3u = true,
                    SupportsMag = true,
                    SupportsEnigma2 = true,
                    OutputMpegTs = outputMpegTs,
                    OutputHls = outputHls,
                    StrictStbDeviceId = strictStbDeviceId,
                    AllowRestream = false,
                    MaxConnections = maxConnections,
                    AllowMultipleCountries = allowMultipleCountries
                },
                [Fluxy.Core.Users.Utils.BaseUserGroups.Clients],
                bouquetIds,
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateEpgSourceAsync(string name)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateEpgSourceAsync(
                scope.ServiceProvider,
                name,
                "https://epg-player.test/guide.xml",
                cancellationToken: ct);
        }

        protected async Task ReplaceProgrammesAsync(
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await repository.ReplaceForSourceAsync(sourceId, programmes, refreshedAt, token);
                    await unitOfWork.SaveChangesAsync(token);

                    return true;
                },
                ct);
        }

        protected static EpgData Programme(
            Guid sourceId,
            string channelId,
            string title,
            DateTimeOffset start,
            DateTimeOffset end,
            string? description = null,
            string? language = null) => new()
        {
            Id = Guid.NewGuid(),
            SourceId = sourceId,
            ChannelId = channelId,
            Title = title,
            Language = language,
            StartDate = start,
            EndDate = end,
            Description = description
        };

        protected async Task PlantConnectionLogAsync(
            Guid subscriptionId,
            Guid streamId,
            DateTimeOffset startedAt,
            DateTimeOffset? endedAt = null)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                subscriptionId,
                ConnectionStreamKind.VideoStream,
                streamId,
                startedAt,
                endedAt: endedAt,
                cancellationToken: ct);
        }

        protected async Task<HttpResponseMessage> SendPlayerAsync(
            string path,
            string remoteAddress = "203.0.113.5",
            string? userAgent = "Mozilla/5.0 (Player)",
            CancellationToken cancellationToken = default)
            => await SendPublicAsync(
                path,
                remoteAddress,
                userAgent: userAgent,
                cancellationToken: cancellationToken);

        protected static async Task<JsonDocument> ReadPlayerJsonAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken = default)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonDocument.Parse(text);
        }

        protected async Task<IConnectionMultiplexer> ConnectRedisAsync()
        {
            var options = ConfigurationOptions.Parse(Fixture.RedisConnectionString);
            options.AllowAdmin = true;
            options.AbortOnConnectFail = false;

            return await ConnectionMultiplexer.ConnectAsync(options);
        }
    }
}
