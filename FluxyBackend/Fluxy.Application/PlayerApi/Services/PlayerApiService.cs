using Fluxy.Application.PlayerApi.Utils;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.PlayerApi.Interfaces;
using Fluxy.Core.PlayerApi.ReadModels;
using Fluxy.Core.PlayerApi.Repositories;
using Fluxy.Core.PlayerApi.Rows;
using Fluxy.Core.PlayerApi.Utils;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.Application.PlayerApi.Services
{
    /// <summary>
    /// Builds every public Player API answer: resolves the subscription's effective bouquets,
    /// maps only the allowlisted public fields, resolves XMLTV channel ids through the shared
    /// resolver and stores successful JSON in the fail-open Redis cache.
    /// </summary>
    public sealed class PlayerApiService : IPlayerApiService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IServerRepository _servers;
        private readonly IPlayerApiRepository _player;
        private readonly IPlayerApiCache _cache;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IEpgChannelIdResolver _channelIds;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlayerApiService"/> class.
        /// </summary>
        /// <param name="subscriptions">Subscription repository for base info.</param>
        /// <param name="servers">Server repository for the main server row.</param>
        /// <param name="player">Player API content repository.</param>
        /// <param name="cache">Fail-open Redis response cache.</param>
        /// <param name="settings">Settings snapshot for service name and timezone.</param>
        /// <param name="channelIds">Shared cached XMLTV channel-id resolver.</param>
        /// <param name="time">Clock the short-EPG window is selected against.</param>
        public PlayerApiService(
            ISubscriptionRepository subscriptions,
            IServerRepository servers,
            IPlayerApiRepository player,
            IPlayerApiCache cache,
            ISettingsSnapshotProvider settings,
            IEpgChannelIdResolver channelIds,
            TimeProvider time)
        {
            _subscriptions = subscriptions;
            _servers = servers;
            _player = player;
            _cache = cache;
            _settings = settings;
            _channelIds = channelIds;
            _time = time;
        }

        /// <inheritdoc />
        public Task<string?> GetBaseInfoJsonAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
        {
            var key = PlayerApiCacheKey.Build("base_info", playlistId);

            return _cache.GetOrAddAsync(
                key,
                PlayerApiCacheTtls.BaseInfo,
                async token =>
                {
                    var access = await _subscriptions.GetPublicAccessAsync(
                        playlistId,
                        magMac: null,
                        playToken: null,
                        token);

                    if (access is null)
                    {
                        return null;
                    }

                    var detail = await _subscriptions.GetAsync(access.Id, token);

                    if (detail is null)
                    {
                        return null;
                    }

                    var activeConnections = await _player.CountActiveConnectionsAsync(access.Id, token);
                    var server = await _servers.GetAsync(MainServer.Id, token);
                    var settings = _settings.ApplicationSnapshot;
                    var outputFormats = detail.Derived?.OutputFormats ?? detail.OutputFormats;

                    var info = new PlayerApiBaseInfo
                    {
                        Server = new PlayerApiServerInfo
                        {
                            Name = settings.ServiceName,
                            Host = ResolveServerHost(server),
                            Port = server?.Port ?? MainServer.FallbackPort,
                            Timezone = settings.DefaultTimeZone
                        },
                        Subscription = new PlayerApiSubscriptionInfo
                        {
                            PlaylistId = detail.PlaylistId ?? playlistId,
                            TariffPlan = detail.TariffPlanName,
                            Status = StatusWireName(detail.Status),
                            ExpirationDate = detail.ExpireAt,
                            IsTrial = detail.Derived?.IsTrial ?? detail.IsTrial,
                            MaxConnections = detail.Derived?.MaxConnections ?? detail.MaxConnections,
                            ActiveConnections = activeConnections,
                            AllowedOutputFormats = OutputFormatNames(outputFormats)
                        }
                    };

                    return PlayerApiJson.Serialize(info);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetVideoStreamsJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiVideoStreamItem>(
                "video_streams",
                playlistId,
                pathId: null,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var formats = await _player.GetEffectiveOutputFormatsAsync(playlistId, token);
                    var rows = await _player.GetVideoStreamsAsync(
                        bouquets,
                        categoryId: null,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(
                        rows,
                        normalizedPage,
                        normalizedLimit,
                        row => MapVideoStream(row, formats));
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetVideoStreamsByCategoryJsonAsync(
            string playlistId,
            string? categoryId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiVideoStreamItem>(
                "video_streams_category",
                playlistId,
                categoryId,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var parsed = TryParseGuid(categoryId);

                    if (parsed is null)
                    {
                        return EmptyPage<PlayerApiVideoStreamItem>(normalizedPage, normalizedLimit);
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var formats = await _player.GetEffectiveOutputFormatsAsync(playlistId, token);
                    var rows = await _player.GetVideoStreamsAsync(
                        bouquets,
                        parsed,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(
                        rows,
                        normalizedPage,
                        normalizedLimit,
                        row => MapVideoStream(row, formats));
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetVideoCategoriesJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
            => GetCategoriesJsonAsync(
                "video_categories",
                ContentType.VideoStream,
                playlistId,
                page,
                limit,
                cancellationToken);

        /// <inheritdoc />
        public Task<string> GetAudioStreamsJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiAudioStreamItem>(
                "audio_streams",
                playlistId,
                pathId: null,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetAudioStreamsAsync(
                        bouquets,
                        categoryId: null,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapAudioStream);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetAudioStreamsByCategoryJsonAsync(
            string playlistId,
            string? categoryId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiAudioStreamItem>(
                "audio_streams_category",
                playlistId,
                categoryId,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var parsed = TryParseGuid(categoryId);

                    if (parsed is null)
                    {
                        return EmptyPage<PlayerApiAudioStreamItem>(normalizedPage, normalizedLimit);
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetAudioStreamsAsync(
                        bouquets,
                        parsed,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapAudioStream);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetAudioCategoriesJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
            => GetCategoriesJsonAsync(
                "audio_categories",
                ContentType.AudioStream,
                playlistId,
                page,
                limit,
                cancellationToken);

        /// <inheritdoc />
        public Task<string> GetVodsJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiVodListItem>(
                "vods",
                playlistId,
                pathId: null,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetVodsAsync(
                        bouquets,
                        categoryId: null,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapVodList);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetVodsByCategoryJsonAsync(
            string playlistId,
            string? categoryId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiVodListItem>(
                "vods_category",
                playlistId,
                categoryId,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var parsed = TryParseGuid(categoryId);

                    if (parsed is null)
                    {
                        return EmptyPage<PlayerApiVodListItem>(normalizedPage, normalizedLimit);
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetVodsAsync(
                        bouquets,
                        parsed,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapVodList);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetVodCategoriesJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
            => GetCategoriesJsonAsync(
                "vod_categories",
                ContentType.VideoOnDemand,
                playlistId,
                page,
                limit,
                cancellationToken);

        /// <inheritdoc />
        public Task<string?> GetVodInfoJsonAsync(
            string playlistId,
            string? vodId,
            CancellationToken cancellationToken = default)
        {
            var key = PlayerApiCacheKey.Build("vod_info", playlistId, vodId);

            return _cache.GetOrAddAsync(
                key,
                PlayerApiCacheTtls.Content,
                async token =>
                {
                    var parsed = TryParseGuid(vodId);

                    if (parsed is null)
                    {
                        return null;
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var row = await _player.GetVodInfoAsync(parsed.Value, bouquets, token);

                    if (row is null)
                    {
                        return null;
                    }

                    var info = new PlayerApiVodInfo
                    {
                        Id = row.Id,
                        Name = row.Name,
                        CategoryId = row.CategoryId,
                        Genres = row.Genres,
                        CoverImageUrl = row.PosterUrl,
                        Rating = row.Rating,
                        ImdbId = row.ImdbId,
                        BackdropUrl = row.BackdropUrl,
                        Description = row.Plot,
                        Cast = row.Cast,
                        Director = row.Director,
                        ReleaseDate = row.ReleaseDate,
                        Country = row.CountryCode,
                        CreatedAt = row.CreatedAt
                    };

                    return PlayerApiJson.Serialize(info);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetSeriesJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiSeriesListItem>(
                "series",
                playlistId,
                pathId: null,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetSeriesAsync(
                        bouquets,
                        categoryId: null,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapSeriesList);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetSeriesByCategoryJsonAsync(
            string playlistId,
            string? categoryId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiSeriesListItem>(
                "series_category",
                playlistId,
                categoryId,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var parsed = TryParseGuid(categoryId);

                    if (parsed is null)
                    {
                        return EmptyPage<PlayerApiSeriesListItem>(normalizedPage, normalizedLimit);
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetSeriesAsync(
                        bouquets,
                        parsed,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(rows, normalizedPage, normalizedLimit, MapSeriesList);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string> GetSeriesCategoriesJsonAsync(
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken = default)
            => GetCategoriesJsonAsync(
                "series_categories",
                ContentType.Series,
                playlistId,
                page,
                limit,
                cancellationToken);

        /// <inheritdoc />
        public Task<string?> GetSeriesInfoJsonAsync(
            string playlistId,
            string? seriesId,
            CancellationToken cancellationToken = default)
        {
            var key = PlayerApiCacheKey.Build("series_info", playlistId, seriesId);

            return _cache.GetOrAddAsync(
                key,
                PlayerApiCacheTtls.Content,
                async token =>
                {
                    var parsed = TryParseGuid(seriesId);

                    if (parsed is null)
                    {
                        return null;
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var row = await _player.GetSeriesInfoAsync(parsed.Value, bouquets, token);

                    if (row is null)
                    {
                        return null;
                    }

                    var episodes = await _player.ListActiveEpisodesAsync(parsed.Value, token);

                    var info = new PlayerApiSeriesInfo
                    {
                        Id = row.Id,
                        Name = row.Name,
                        CategoryId = row.CategoryId,
                        Genres = row.Genres,
                        CoverImageUrl = row.PosterUrl,
                        Rating = row.Rating,
                        ImdbId = row.ImdbId,
                        BackdropUrl = row.BackdropUrl,
                        Description = row.Plot,
                        Cast = row.Cast,
                        Director = row.Director,
                        ReleaseDate = row.ReleaseDate,
                        Country = row.CountryCode,
                        Episodes = episodes.Select(MapEpisode).ToList(),
                        CreatedAt = row.CreatedAt
                    };

                    return PlayerApiJson.Serialize(info);
                },
                cancellationToken);
        }

        /// <inheritdoc />
        public Task<string?> GetEpgJsonAsync(
            string playlistId,
            string? videoStreamId,
            CancellationToken cancellationToken = default)
            => GetProgrammesJsonAsync(
                "epg",
                playlistId,
                videoStreamId,
                shortWindow: false,
                cancellationToken);

        /// <inheritdoc />
        public Task<string?> GetShortEpgJsonAsync(
            string playlistId,
            string? videoStreamId,
            CancellationToken cancellationToken = default)
            => GetProgrammesJsonAsync(
                "short_epg",
                playlistId,
                videoStreamId,
                shortWindow: true,
                cancellationToken);

        private Task<string> GetCategoriesJsonAsync(
            string family,
            ContentType type,
            string playlistId,
            string? page,
            string? limit,
            CancellationToken cancellationToken)
        {
            var (normalizedPage, normalizedLimit) = PlayerApiPagination.Parse(page, limit);

            return GetCachedPageJsonAsync<PlayerApiCategoryItem>(
                family,
                playlistId,
                pathId: null,
                normalizedPage,
                normalizedLimit,
                async token =>
                {
                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var rows = await _player.GetCategoriesAsync(
                        type,
                        bouquets,
                        normalizedPage,
                        normalizedLimit,
                        token);

                    return ToPage(
                        rows,
                        normalizedPage,
                        normalizedLimit,
                        row => new PlayerApiCategoryItem
                        {
                            Id = row.Id,
                            Name = row.Name
                        });
                },
                cancellationToken);
        }

        private async Task<string> GetCachedPageJsonAsync<TItem>(
            string family,
            string playlistId,
            string? pathId,
            int page,
            int limit,
            Func<CancellationToken, Task<PlayerApiPage<TItem>>> build,
            CancellationToken cancellationToken)
        {
            var key = PlayerApiCacheKey.Build(family, playlistId, pathId, page, limit);

            var body = await _cache.GetOrAddAsync(
                key,
                PlayerApiCacheTtls.Content,
                async token => PlayerApiJson.Serialize(await build(token)),
                cancellationToken);

            return body ?? PlayerApiJson.Serialize(EmptyPage<TItem>(page, limit));
        }

        private async Task<string?> GetProgrammesJsonAsync(
            string family,
            string playlistId,
            string? videoStreamId,
            bool shortWindow,
            CancellationToken cancellationToken)
        {
            var key = PlayerApiCacheKey.Build(family, playlistId, videoStreamId);

            return await _cache.GetOrAddAsync(
                key,
                PlayerApiCacheTtls.Guide,
                async token =>
                {
                    var parsed = TryParseGuid(videoStreamId);

                    if (parsed is null)
                    {
                        return null;
                    }

                    var bouquets = await _player.GetEffectiveBouquetIdsAsync(playlistId, token);
                    var target = await _player.GetVisibleRunningVideoStreamAsync(
                        parsed.Value,
                        bouquets,
                        token);

                    if (target is null)
                    {
                        return null;
                    }

                    if (!VideoStreamEpg.Configured(target.EpgSourceId, target.EpgChannelKey))
                    {
                        return PlayerApiJson.Serialize(Array.Empty<PlayerApiProgrammeItem>());
                    }

                    var sourceId = target.EpgSourceId!.Value;
                    var channelKey = target.EpgChannelKey!;
                    var programmes = await _player.ListProgrammesAsync(sourceId, channelKey, token);
                    var selected = shortWindow
                        ? PlayerApiShortEpgWindow.Select(programmes, _time.GetUtcNow())
                        : programmes;
                    var epgChannelId = _channelIds.Resolve(sourceId, channelKey);
                    var hasArchive = target.ArchiveDays > 0;

                    var items = selected
                        .Select(programme => new PlayerApiProgrammeItem
                        {
                            Id = programme.Id,
                            ChannelId = programme.ChannelId,
                            EpgChannelId = epgChannelId,
                            Title = programme.Title,
                            Lang = programme.Language,
                            StartDate = programme.StartDate,
                            EndDate = programme.EndDate,
                            Description = programme.Description,
                            ChannelHasArchive = hasArchive
                        })
                        .ToList();

                    return PlayerApiJson.Serialize(items);
                },
                cancellationToken);
        }

        private PlayerApiVideoStreamItem MapVideoStream(
            PlayerApiVideoStreamRow row,
            SubscriptionOutputFormat formats)
            => new()
            {
                Id = row.Id,
                Name = row.Name,
                Logo = row.LogoUrl,
                EpgChannelId = VideoStreamEpg.Configured(row.EpgSourceId, row.EpgChannelKey)
                    ? _channelIds.Resolve(row.EpgSourceId!.Value, row.EpgChannelKey!)
                    : null,
                CategoryId = row.CategoryId,
                HasArchive = row.ArchiveDays > 0,
                ArchiveDays = row.ArchiveDays,
                CreatedAt = row.CreatedAt,
                StreamType = PlayerApiStreamTypes.WireName(row.Type),
                HlsCapable = PlayerApiStreamTypes.IsHlsCapableType(row.Type)
                    && formats.HasFlag(SubscriptionOutputFormat.Hls)
            };

        private static PlayerApiAudioStreamItem MapAudioStream(PlayerApiAudioStreamRow row)
            => new()
            {
                Id = row.Id,
                Name = row.Name,
                Logo = row.LogoUrl,
                CategoryId = row.CategoryId,
                CreatedAt = row.CreatedAt
            };

        private static PlayerApiVodListItem MapVodList(PlayerApiVodListRow row)
            => new()
            {
                Id = row.Id,
                Name = row.Name,
                CategoryId = row.CategoryId,
                CoverImageUrl = row.PosterUrl,
                Rating = row.Rating,
                CreatedAt = row.CreatedAt
            };

        private static PlayerApiSeriesListItem MapSeriesList(PlayerApiSeriesListRow row)
            => new()
            {
                Id = row.Id,
                Name = row.Name,
                CategoryId = row.CategoryId,
                CoverImageUrl = row.PosterUrl,
                Rating = row.Rating,
                CreatedAt = row.CreatedAt
            };

        private static PlayerApiEpisodeItem MapEpisode(PlayerApiEpisodeRow row)
            => new()
            {
                Id = row.Id,
                Season = row.SeasonNumber,
                Episode = row.EpisodeNumber,
                Name = row.Name,
                ImdbId = row.ImdbId,
                ImageUrl = row.ImageUrl,
                Description = row.Plot,
                ReleaseDate = row.ReleaseDate,
                Rating = row.Rating
            };

        private static PlayerApiPage<TItem> ToPage<TItem, TRow>(
            PlayerApiPageRow<TRow> rows,
            int page,
            int limit,
            Func<TRow, TItem> map)
            => new()
            {
                Items = rows.Items.Select(map).ToList(),
                Page = page,
                Limit = limit,
                Total = rows.Total
            };

        private static PlayerApiPage<TItem> EmptyPage<TItem>(int page, int limit)
            => new()
            {
                Items = [],
                Page = page,
                Limit = limit,
                Total = 0
            };

        private static Guid? TryParseGuid(string? value)
            => Guid.TryParse(value, out var parsed) ? parsed : null;

        private static string ResolveServerHost(Fluxy.Core.Servers.Models.Server? server)
        {
            if (server is not null)
            {
                if (!string.IsNullOrWhiteSpace(server.Hostname))
                {
                    return server.Hostname;
                }

                if (!string.IsNullOrWhiteSpace(server.Ip))
                {
                    return server.Ip;
                }
            }

            return MainServer.FallbackIp;
        }

        private static string StatusWireName(SubscriptionStatus status) => status switch
        {
            SubscriptionStatus.Active => "active",
            SubscriptionStatus.Trial => "trial",
            SubscriptionStatus.Expired => "expired",
            SubscriptionStatus.Blocked => "blocked",
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Unknown subscription status.")
        };

        private static IReadOnlyList<string> OutputFormatNames(SubscriptionOutputFormat formats)
        {
            var names = new List<string>(2);

            if (formats.HasFlag(SubscriptionOutputFormat.MpegTs))
            {
                names.Add("ts");
            }

            if (formats.HasFlag(SubscriptionOutputFormat.Hls))
            {
                names.Add("hls");
            }

            return names;
        }
    }
}
