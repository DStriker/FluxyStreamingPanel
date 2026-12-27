using Fluxy.Application.Users.Utils;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Epg.Commands;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Repositories;
using Fluxy.Core.Series.Commands;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Servers.Interfaces;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Tickets.Commands;
using Fluxy.Core.Tickets.Repositories;
using Fluxy.Core.Transcoding.Commands;
using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Users.Commands;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Repositories;
using Fluxy.Core.Users.Utils;
using Fluxy.Core.Vod.Commands;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Infrastructure
{
    /// <summary>
    /// Creates the rows a test starts from without going through the API.
    /// </summary>
    public static class TestDataSeeder
    {
        /// <summary>
        /// Recreates the three groups the installation cannot operate without, with the permissions
        /// the catalog assigns to their roles.
        /// </summary>
        public static async Task EnsureBaseGroupsAsync(
            IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            var groups = services.GetRequiredService<IUserGroupRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            await EnsureBaseGroupsAsync(groups, unitOfWork, cancellationToken);
        }

        /// <summary>
        /// Recreates the three base groups through repositories already resolved from a scope.
        /// </summary>
        public static async Task EnsureBaseGroupsAsync(
            IUserGroupRepository groups,
            IUnitOfWork unitOfWork,
            CancellationToken cancellationToken = default)
        {
            foreach (var role in new[] { UserRole.Client, UserRole.Reseller, UserRole.Admin })
            {
                var id = BaseUserGroups.ForRole(role);
                var wanted = UserPermissionCatalog.ForRole(role).ToHashSet();
                var existing = await groups.GetSummaryAsync(id, cancellationToken);

                if (existing is null)
                {
                    await groups.AddWithPermissionsAsync(
                        new NewUserGroup
                        {
                            Id = id,
                            Name = BaseUserGroups.NameOf(role),
                            Role = role,
                            Status = UserStatus.Registered
                        },
                        wanted,
                        cancellationToken);

                    continue;
                }

                if (existing.Role != role)
                {
                    await groups.SetRoleAsync(id, role, cancellationToken);
                }

                if (existing.Status != UserStatus.Registered)
                {
                    await groups.SetStatusAsync(id, UserStatus.Registered, cancellationToken);
                }

                var current = (await groups.GetPermissionsAsync(id, cancellationToken)).ToHashSet();
                if (!current.SetEquals(wanted))
                {
                    await groups.ReplacePermissionsAsync(id, wanted, cancellationToken);
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// Recreates the main server row through the seeder, so every test starts with the row
        /// the installation cannot operate without.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The seeder is idempotent and reads the identity through the interface, so this is the
        /// same call the composition root makes on startup - and the same row. It runs after the
        /// truncation, because the reset removes every table that is not the migration history.
        /// </remarks>
        public static async Task EnsureMainServerAsync(
            IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            var seeder = services.GetRequiredService<IServerSeeder>();

            await seeder.SeedAsync(cancellationToken);
        }

        /// <summary>
        /// Creates an account in its role's base group, or in <paramref name="groupId"/> when one is
        /// named. The password is hashed with a low cost factor; only tests ever read it.
        /// </summary>
        public static async Task<Guid> CreateUserAsync(
            IServiceProvider services,
            string username,
            string password,
            UserRole role,
            UserStatus status = UserStatus.Registered,
            Guid? groupId = null,
            string? email = null,
            string? timeZone = null,
            bool geoProtectionEnabled = false,
            bool bindSessionToIp = false,
            int credits = 0,
            CancellationToken cancellationToken = default)
        {
            var users = services.GetRequiredService<IUserRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();
            var now = DateTimeOffset.UtcNow;

            var id = await users.AddAsync(
                new NewAccount
                {
                    Username = username,
                    Email = EmailNormalizer.Normalize(email ?? $"{username}@example.test"),
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
                    GroupId = groupId ?? BaseUserGroups.ForRole(role),
                    Status = status,
                    RegisteredAt = status is UserStatus.Unregistered ? null : now,
                    TimeZone = timeZone,
                    GeoProtectionEnabled = geoProtectionEnabled,
                    BindSessionToIp = bindSessionToIp,
                    Credits = credits
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a transcoding profile through the Core repository, so a test that needs a
        /// profile to reference does not have to go through the profile surface first.
        /// </summary>
        public static async Task<Guid> CreateTranscodingProfileAsync(
            IServiceProvider services,
            string name,
            CancellationToken cancellationToken = default)
        {
            var profiles = services.GetRequiredService<ITranscodingProfileRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await profiles.AddAsync(
                new TranscodingProfileWrite
                {
                    Name = name,
                    VideoCodec = VideoCodec.Libx264,
                    AudioCodec = AudioCodec.Aac,
                    Preset = TranscodingPreset.Default
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a custom group with the permissions the role is allowed to hold.
        /// </summary>
        public static async Task<Guid> CreateGroupAsync(
            IServiceProvider services,
            string name,
            UserRole role,
            UserStatus status = UserStatus.Registered,
            CancellationToken cancellationToken = default,
            params UserPermission[] permissions)
        {
            var groups = services.GetRequiredService<IUserGroupRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var wanted = permissions
                .Where(permission => UserPermissionCatalog.IsValidForRole(permission, role))
                .ToHashSet();

            var id = await groups.AddWithPermissionsAsync(
                new NewUserGroup
                {
                    Name = name,
                    Role = role,
                    Status = status
                },
                wanted,
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a server row through the Core repository, so a test that needs a second server
        /// does not have to walk the servers surface first.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name, unique across the installation.</param>
        /// <param name="ip">Address the row carries.</param>
        /// <param name="port">Port the row carries.</param>
        /// <param name="status">State the row is written in.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier the row carries.</returns>
        public static async Task<Guid> CreateServerAsync(
            IServiceProvider services,
            string name,
            string ip = "203.0.113.7",
            int port = 6200,
            Fluxy.Core.Servers.Enums.ServerStatus status = Fluxy.Core.Servers.Enums.ServerStatus.Active,
            CancellationToken cancellationToken = default)
        {
            var servers = services.GetRequiredService<Fluxy.Core.Servers.Repositories.IServerRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await servers.AddAsync(
                new Fluxy.Core.Servers.Commands.ServerWrite
                {
                    Name = name,
                    Ip = ip,
                    Port = port,
                    ClientCount = 0,
                    OsName = "Debian 12",
                    NetworkInterface = "eth0",
                    Latency = 0,
                    Status = status,
                    GuaranteedSpeedKbps = 0,
                    TimeshiftOnly = false,
                    CountryCodes = []
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a tariff plan through the Core repository with explicit service-support flags,
        /// so client capability and edit tests can plant supported, unsupported and trial plans.
        /// </summary>
        public static async Task<Guid> CreateTariffPlanAsync(
            IServiceProvider services,
            string name,
            bool supportsM3u = true,
            bool supportsMag = true,
            bool supportsEnigma2 = true,
            bool isTrial = false,
            CancellationToken cancellationToken = default)
        {
            var plans = services.GetRequiredService<ITariffPlanRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await plans.AddAsync(
                new NewTariffPlan
                {
                    Name = name,
                    IsTrial = isTrial,
                    Cost = 0,
                    DurationValue = 1,
                    DurationUnit = TariffPlanDurationUnit.Months,
                    SupportsM3u = supportsM3u,
                    SupportsMag = supportsMag,
                    SupportsEnigma2 = supportsEnigma2,
                    OutputMpegTs = true,
                    OutputHls = true,
                    StrictStbDeviceId = false,
                    AllowRestream = false,
                    MaxConnections = 2,
                    AllowMultipleCountries = true
                },
                [BaseUserGroups.Clients],
                [],
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a subscription owned by <paramref name="ownerId"/> and issued by
        /// <paramref name="issuerId"/>, carrying a playlist and no bouquets.
        /// </summary>
        /// <remarks>
        /// Planted through the Core repository, like every other row this class writes. The
        /// service's minimum-one-bouquet rule is a rule of the service, not of the table, and a
        /// test that only needs an owner for a connection has no reason to walk the bouquet
        /// surface to get one.
        /// </remarks>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="ownerId">Account the subscription belongs to.</param>
        /// <param name="issuerId">Account that issues it.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <param name="magMac">
        /// Canonical MAG address to store, or null. The MAG event tests need a subscription that
        /// has a device to send to; everything that does not care passes nothing.
        /// </param>
        /// <param name="preferredServerId">
        /// Server the subscription is placed on, or null. The dashboard's preferred-server groups
        /// are read from this column, so a test that needs a group plants it here.
        /// </param>
        /// <param name="expireAt">
        /// Moment the subscription lapses, or null for "never expires". A test that needs an
        /// expired row plants a past instant, and one that needs the expiry ordering plants two.
        /// </param>
        /// <param name="isTrial">Whether the row is a trial, which the computed status reads.</param>
        /// <param name="maxConnections">Connection ceiling, or null for unlimited.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<Guid> CreateSubscriptionAsync(
            IServiceProvider services,
            Guid ownerId,
            Guid issuerId,
            CancellationToken cancellationToken = default,
            string? magMac = null,
            Guid? preferredServerId = null,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            int? maxConnections = null,
            string? enigma2Mac = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            bool isRestreamer = false,
            SubscriptionOutputFormat outputFormats = SubscriptionOutputFormat.MpegTs,
            bool isIspLock = false,
            bool isCountryLock = false,
            bool isStbLock = false,
            Guid? tariffPlanId = null,
            string? playlistId = null,
            bool includePlaylist = true)
        {
            var subscriptions = services.GetRequiredService<ISubscriptionRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await subscriptions.AddAsync(
                new NewSubscription
                {
                    UserId = ownerId,
                    ResellerId = issuerId,
                    PlaylistId = includePlaylist
                        ? (playlistId ?? Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()))
                        : null,
                    ExpireAt = expireAt,
                    TariffPlanId = tariffPlanId,
                    MaxConnections = maxConnections,
                    IsTrial = isTrial,
                    MagMac = magMac,
                    Enigma2Mac = enigma2Mac,
                    PreferredServerId = preferredServerId,
                    IpWhitelist = ipWhitelist ?? [],
                    UserAgentWhitelist = userAgentWhitelist ?? [],
                    IsRestreamer = isRestreamer,
                    OutputFormats = outputFormats,
                    IsIspLock = isIspLock,
                    IsCountryLock = isCountryLock,
                    IsStbLock = isStbLock,
                    BouquetIds = []
                },
                [],
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a video stream of the installation's own, under a category of the kind.
        /// </summary>
        /// <remarks>
        /// A connection names its stream by an opaque identifier with no foreign key, so the title
        /// a page draws is resolved from this row when it exists - which is exactly what these
        /// helpers exist to plant, and why the category has to exist first.
        /// </remarks>
        public static async Task<Guid> CreateVideoStreamAsync(
            IServiceProvider services,
            string name,
            CancellationToken cancellationToken = default,
            VideoStreamStatus status = VideoStreamStatus.Running)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var streams = services.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Video {Guid.NewGuid():N}",
                    Type = ContentType.VideoStream
                },
                1,
                cancellationToken);

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = VideoStreamType.Permanent,
                    Status = status,
                    CategoryId = categoryId,
                    DelayMinutes = 0,
                    ArchiveDays = 0,
                    VodItems = [],
                    Sources = ["http://example.test/stream"],
                    Files = []
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>Creates an audio stream of the installation's own, under a category of the kind.</summary>
        public static async Task<Guid> CreateAudioStreamAsync(
            IServiceProvider services,
            string name,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var streams = services.GetRequiredService<IAudioStreamRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Audio {Guid.NewGuid():N}",
                    Type = ContentType.AudioStream
                },
                1,
                cancellationToken);

            var id = await streams.AddAsync(
                new AudioStreamWrite
                {
                    Name = name,
                    Type = AudioStreamType.OnDemand,
                    Status = AudioStreamStatus.Running,
                    CategoryId = categoryId,
                    Sources = ["http://example.test/audio"]
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a guide source through the Core repository, so a guide test has a real row
        /// without walking the admin source surface first.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name, unique across the installation.</param>
        /// <param name="url">Absolute http(s) address the guide is fetched from.</param>
        /// <param name="daysKeep">How many days of programmes the source keeps.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier the row carries.</returns>
        public static async Task<Guid> CreateEpgSourceAsync(
            IServiceProvider services,
            string name,
            string url = "https://example.test/guide.xml",
            int daysKeep = 7,
            CancellationToken cancellationToken = default)
        {
            var sources = services.GetRequiredService<IEpgSourceRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await sources.AddAsync(
                new EpgSourceWrite
                {
                    Name = name,
                    Url = url,
                    DaysKeep = daysKeep
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a video stream carrying the guide source and channel key a guide test needs,
        /// under a category of the kind.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name of the stream.</param>
        /// <param name="epgSourceId">Guide source the stream reads, or null for none.</param>
        /// <param name="epgChannelKey">Channel key inside that guide, or null for none.</param>
        /// <param name="status">Whether the stream is running or stopped.</param>
        /// <param name="logoUrl">Address of the stream's icon, or null for none.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier the stream carries.</returns>
        public static async Task<Guid> CreateVideoStreamWithEpgAsync(
            IServiceProvider services,
            string name,
            Guid? epgSourceId,
            string? epgChannelKey,
            VideoStreamStatus status = VideoStreamStatus.Running,
            string? logoUrl = null,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var streams = services.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Video {Guid.NewGuid():N}",
                    Type = ContentType.VideoStream
                },
                1,
                cancellationToken);

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = VideoStreamType.Permanent,
                    Status = status,
                    CategoryId = categoryId,
                    LogoUrl = logoUrl,
                    DelayMinutes = 0,
                    ArchiveDays = 0,
                    EpgSourceId = epgSourceId,
                    EpgChannelKey = epgChannelKey,
                    VodItems = [],
                    Sources = ["http://example.test/stream"],
                    Files = []
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Creates a video stream carrying the addresses the caller names, under a category of
        /// the kind.
        /// </summary>
        /// <remarks>
        /// The plain helper above always plants one fixed address, which is right for a
        /// connection-log fixture and useless for a source replacement: the run's whole subject
        /// is the text of the addresses. This overload keeps the same rules - a category of the
        /// kind, one save - and lets the caller choose the chain.
        /// </remarks>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name of the stream.</param>
        /// <param name="sources">Addresses of the failover chain, in order.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<Guid> CreateVideoStreamAsync(
            IServiceProvider services,
            string name,
            IReadOnlyList<string> sources,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var streams = services.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Video {Guid.NewGuid():N}",
                    Type = ContentType.VideoStream
                },
                1,
                cancellationToken);

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = VideoStreamType.Permanent,
                    Status = VideoStreamStatus.Running,
                    CategoryId = categoryId,
                    DelayMinutes = 0,
                    ArchiveDays = 0,
                    VodItems = [],
                    Sources = sources,
                    Files = []
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>Creates an audio stream carrying the addresses the caller names.</summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name of the stream.</param>
        /// <param name="sources">Addresses of the failover chain, in order.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<Guid> CreateAudioStreamAsync(
            IServiceProvider services,
            string name,
            IReadOnlyList<string> sources,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var streams = services.GetRequiredService<IAudioStreamRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Audio {Guid.NewGuid():N}",
                    Type = ContentType.AudioStream
                },
                1,
                cancellationToken);

            var id = await streams.AddAsync(
                new AudioStreamWrite
                {
                    Name = name,
                    Type = AudioStreamType.OnDemand,
                    Status = AudioStreamStatus.Running,
                    CategoryId = categoryId,
                    Sources = sources
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>Creates one on-demand item whose source the caller names.</summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name of the item.</param>
        /// <param name="source">Playback address the row stores.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<Guid> CreateVodItemAsync(
            IServiceProvider services,
            string name,
            string source,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var videos = services.GetRequiredService<IVodRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Video on demand {Guid.NewGuid():N}",
                    Type = ContentType.VideoOnDemand
                },
                1,
                cancellationToken);

            var id = await videos.AddAsync(
                new VodItemWrite
                {
                    Name = name,
                    Status = VodStatus.Active,
                    Type = VodType.Relay,
                    CategoryId = categoryId,
                    Source = source,
                    Cast = [],
                    Genres = []
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>Creates one series with a single episode whose source the caller names.</summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="name">Display name of the series.</param>
        /// <param name="episodeName">Display name of the episode.</param>
        /// <param name="source">Playback address the episode stores.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifiers of the series and the episode.</returns>
        public static async Task<(Guid SeriesId, Guid EpisodeId)> CreateSeriesWithEpisodeAsync(
            IServiceProvider services,
            string name,
            string episodeName,
            string source,
            CancellationToken cancellationToken = default)
        {
            var categories = services.GetRequiredService<IContentCategoryRepository>();
            var series = services.GetRequiredService<ISeriesRepository>();
            var episodes = services.GetRequiredService<IEpisodeRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var categoryId = await categories.AddAsync(
                new NewContentCategory
                {
                    Name = $"Series {Guid.NewGuid():N}",
                    Type = ContentType.Series
                },
                1,
                cancellationToken);

            var seriesId = await series.AddAsync(
                new SeriesWrite
                {
                    Name = name,
                    Status = SeriesStatus.Active,
                    CategoryId = categoryId,
                    Cast = [],
                    Genres = []
                },
                cancellationToken);

            var episodeId = await episodes.AddAsync(
                new EpisodeWrite
                {
                    SeriesId = seriesId,
                    SeasonNumber = 1,
                    EpisodeNumber = 1,
                    Name = episodeName,
                    Source = source,
                    Status = EpisodeStatus.Active,
                    Type = EpisodeType.Relay
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return (seriesId, episodeId);
        }

        /// <summary>
        /// Reads one video stream's stored source rows directly, so a test can prove a write
        /// changed the address and nothing else about the row.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="streamId">Stream whose chain is read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture, read-only.</b> The production read path returns the
        /// addresses as strings and no identifier or audit column, so the in-place claim - the
        /// same row, the same position, the same <c>created_at</c> - cannot be asserted through
        /// the API. The statement names the table and its columns, never an entity or a context,
        /// which is the rule every fixture in this class follows.
        /// </remarks>
        public static async Task<IReadOnlyList<(Guid Id, int Position, string Url, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)>> ReadVideoSourceRowsAsync(
            NpgsqlConnection connection,
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select id, position, url, created_at, updated_at from video_stream_sources " +
                "where stream_id = @stream_id order by position",
                connection);

            command.Parameters.AddWithValue("stream_id", streamId);

            return await ReadSourceRowsAsync(command, cancellationToken);
        }

        /// <summary>Reads one audio stream's stored source rows directly.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="streamId">Stream whose chain is read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<IReadOnlyList<(Guid Id, int Position, string Url, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)>> ReadAudioSourceRowsAsync(
            NpgsqlConnection connection,
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select id, position, url, created_at, updated_at from audio_stream_sources " +
                "where stream_id = @stream_id order by position",
                connection);

            command.Parameters.AddWithValue("stream_id", streamId);

            return await ReadSourceRowsAsync(command, cancellationToken);
        }

        /// <summary>Reads one on-demand row's source and audit columns directly.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="id">Identifier of the item.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<(string Source, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)> ReadVodSourceAsync(
            NpgsqlConnection connection,
            Guid id,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select source, created_at, updated_at from vod_items where id = @id",
                connection);

            command.Parameters.AddWithValue("id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            Assert.True(await reader.ReadAsync(cancellationToken), "No on-demand row with that id.");

            return (
                reader.GetString(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2));
        }

        /// <summary>Reads one episode's source and audit columns directly.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="id">Identifier of the episode.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<(string Source, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)> ReadEpisodeSourceAsync(
            NpgsqlConnection connection,
            Guid id,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select source, created_at, updated_at from series_episodes where id = @id",
                connection);

            command.Parameters.AddWithValue("id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            Assert.True(await reader.ReadAsync(cancellationToken), "No episode row with that id.");

            return (
                reader.GetString(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2));
        }

        /// <summary>
        /// Sets the source the relaying process reports on a video stream, so a test can prove a
        /// replacement leaves it alone.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="streamId">Stream to stamp.</param>
        /// <param name="activeSource">Address the relaying process is reported to use.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> <c>active_source</c> is written by the relaying
        /// process and by nothing in this application - the service deliberately never touches
        /// it - so planting one through the API is impossible by design. The statement names the
        /// table and one column.
        /// </remarks>
        public static async Task SetActiveSourceAsync(
            NpgsqlConnection connection,
            Guid streamId,
            string activeSource,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "update video_streams set active_source = @active_source where id = @id",
                connection);

            command.Parameters.AddWithValue("active_source", activeSource);
            command.Parameters.AddWithValue("id", streamId);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Reads the source the relaying process reports on a video stream.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="streamId">Stream to read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<string?> ReadActiveSourceAsync(
            NpgsqlConnection connection,
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select active_source from video_streams where id = @id",
                connection);

            command.Parameters.AddWithValue("id", streamId);

            var value = await command.ExecuteScalarAsync(cancellationToken);

            return value is DBNull or null ? null : (string)value;
        }

        /// <summary>
        /// Moves a row's audit stamps into the past, so a replacement has something to move
        /// them forward from.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="streamId">Stream whose source rows are aged.</param>
        /// <param name="stamp">Instant both audit columns are set to.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> The audit columns are stamped by the context and are
        /// not writable through any service, which is the property that makes them evidence. A
        /// test that wants to prove a write moved <c>updated_at</c> without moving
        /// <c>created_at</c> has to place the row in the past first, and this is the only way to
        /// do it. The statement names the table and two columns.
        /// </remarks>
        public static async Task AgeVideoSourceRowsAsync(
            NpgsqlConnection connection,
            Guid streamId,
            DateTimeOffset stamp,
            CancellationToken cancellationToken = default)
            => await AgeAsync(
                connection,
                "video_stream_sources",
                "stream_id",
                streamId,
                stamp,
                cancellationToken);

        /// <summary>Moves an on-demand row's audit stamps into the past.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="id">Identifier of the item.</param>
        /// <param name="stamp">Instant both audit columns are set to.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task AgeVodRowAsync(
            NpgsqlConnection connection,
            Guid id,
            DateTimeOffset stamp,
            CancellationToken cancellationToken = default)
            => await AgeAsync(connection, "vod_items", "id", id, stamp, cancellationToken);

        /// <summary>Moves an episode's audit stamps into the past.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="id">Identifier of the episode.</param>
        /// <param name="stamp">Instant both audit columns are set to.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task AgeEpisodeRowAsync(
            NpgsqlConnection connection,
            Guid id,
            DateTimeOffset stamp,
            CancellationToken cancellationToken = default)
            => await AgeAsync(connection, "series_episodes", "id", id, stamp, cancellationToken);

        /// <summary>The one statement every aging helper runs.</summary>
        private static async Task AgeAsync(
            NpgsqlConnection connection,
            string table,
            string keyColumn,
            Guid key,
            DateTimeOffset stamp,
            CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                $"update {table} set created_at = @stamp, updated_at = @stamp " +
                $"where {keyColumn} = @key",
                connection);

            command.Parameters.AddWithValue("stamp", stamp);
            command.Parameters.AddWithValue("key", key);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Reads the rows a source query returns, in the order the query names.</summary>
        private static async Task<IReadOnlyList<(Guid Id, int Position, string Url, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)>> ReadSourceRowsAsync(
            NpgsqlCommand command,
            CancellationToken cancellationToken)
        {
            var rows = new List<(Guid, int, string, DateTimeOffset, DateTimeOffset)>();

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add((
                    reader.GetGuid(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetFieldValue<DateTimeOffset>(4)));
            }

            return rows;
        }

        /// <summary>
        /// Plants one connection log row directly, and returns its identifier.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="subscriptionId">Subscription the connection was made under.</param>
        /// <param name="streamKind">Which medium it delivered.</param>
        /// <param name="streamId">Opaque identifier of the stream.</param>
        /// <param name="startedAt">When the session opened.</param>
        /// <param name="endedAt">When it finished, or null while it is live.</param>
        /// <param name="ip">Address the session came from.</param>
        /// <param name="userAgent">User agent the session presented, or null.</param>
        /// <param name="countryCode">Stored upper-case country, or null.</param>
        /// <param name="isp">Stored provider, or null.</param>
        /// <param name="broadcastPid">Reported process identifier, or null.</param>
        /// <param name="serverId">Server that served the connection, or null for unattributed.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// <b>A deliberate SQL fixture.</b> A connection log row has no capture path in this pass -
        /// the process that relays a stream will own it - and the row itself carries nothing but
        /// stored values, so it is written as a plain statement naming exactly the columns the
        /// assertion reads.
        /// </para>
        /// <para>
        /// The insert intent that does exist, <see cref="IConnectionLogRepository.AddRangeAsync"/>,
        /// cannot serve this fixture: it answers <c>int</c> - how many rows it staged - and the row's
        /// identifier is generated inside the entity, so the caller never learns the id a test has
        /// to assert a filtered page against. Its remarks also place it with the Development trial
        /// seeder, and no production endpoint reaches it. The statement below is what gives the
        /// test the id it needs.
        /// </para>
        /// <para>
        /// It names the table and its columns, exactly as the expired-registration-code fixture
        /// names <c>users</c>, and never an entity, a context or any other persistence type - the
        /// rule the test project follows. Everything the row points at - the account, the
        /// subscription, the stream - is planted through its Core repository above.
        /// </para>
        /// </remarks>
        public static async Task<Guid> PlantConnectionLogAsync(
            NpgsqlConnection connection,
            Guid subscriptionId,
            ConnectionStreamKind streamKind,
            Guid streamId,
            DateTimeOffset startedAt,
            DateTimeOffset? endedAt = null,
            string ip = "203.0.113.9",
            string? userAgent = "Mozilla/5.0 (Test)",
            string? countryCode = "DE",
            string? isp = "Example ISP",
            int? broadcastPid = null,
            Guid? serverId = null,
            CancellationToken cancellationToken = default)
        {
            var id = Guid.NewGuid();

            await using var command = new NpgsqlCommand(
                "insert into connection_logs " +
                "(id, subscription_id, stream_kind, stream_id, server_id, ip, user_agent, country_code, " +
                "isp, started_at, ended_at, broadcast_pid, created_at, updated_at) " +
                "values (@id, @subscription_id, @stream_kind, @stream_id, @server_id, @ip, @user_agent, " +
                "@country_code, @isp, @started_at, @ended_at, @broadcast_pid, @now, @now)",
                connection);

            var now = DateTimeOffset.UtcNow;

            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("subscription_id", subscriptionId);
            command.Parameters.AddWithValue("stream_kind", (short)streamKind);
            command.Parameters.AddWithValue("stream_id", streamId);
            command.Parameters.AddWithValue("server_id", (object?)serverId ?? DBNull.Value);
            command.Parameters.AddWithValue("ip", ip);
            command.Parameters.AddWithValue("user_agent", (object?)userAgent ?? DBNull.Value);
            command.Parameters.AddWithValue("country_code", (object?)countryCode ?? DBNull.Value);
            command.Parameters.AddWithValue("isp", (object?)isp ?? DBNull.Value);
            command.Parameters.AddWithValue("started_at", startedAt);
            command.Parameters.AddWithValue("ended_at", (object?)endedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("broadcast_pid", (object?)broadcastPid ?? DBNull.Value);
            command.Parameters.AddWithValue("now", now);

            await command.ExecuteNonQueryAsync(cancellationToken);

            return id;
        }

        /// <summary>Counts the connection log rows, so a test can prove a refusal wrote nothing.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<int> CountConnectionLogsAsync(
            NpgsqlConnection connection,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from connection_logs",
                connection);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        /// <summary>
        /// Plants one credit log row directly, and returns its identifier.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="resellerId">Reseller whose balance the row moved.</param>
        /// <param name="issuedById">Issuer, or null on a reseller-spent row.</param>
        /// <param name="amount">Signed change.</param>
        /// <param name="description">English sentence of the change.</param>
        /// <param name="createdAt">Creation instant, so an ordering or a range can be pinned.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> The production write path is the account service, and
        /// it stamps <c>created_at</c> with the request's own clock; a test that has to pin two
        /// rows to the same instant, or to place one outside a chosen range, cannot reach that
        /// instant through the API. The statement names the table and its columns - never an
        /// entity or a context - which is the rule the connection log fixture follows too.
        /// </remarks>
        public static async Task<Guid> PlantCreditLogAsync(
            NpgsqlConnection connection,
            Guid resellerId,
            Guid? issuedById,
            int amount,
            string description,
            DateTimeOffset createdAt,
            CancellationToken cancellationToken = default)
        {
            var id = Guid.NewGuid();

            await using var command = new NpgsqlCommand(
                "insert into credit_logs " +
                "(id, reseller_id, issued_by_id, amount, description, created_at, updated_at) " +
                "values (@id, @reseller_id, @issued_by_id, @amount, @description, @created_at, @created_at)",
                connection);

            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("reseller_id", resellerId);
            command.Parameters.AddWithValue("issued_by_id", (object?)issuedById ?? DBNull.Value);
            command.Parameters.AddWithValue("amount", amount);
            command.Parameters.AddWithValue("description", description);
            command.Parameters.AddWithValue("created_at", createdAt);

            await command.ExecuteNonQueryAsync(cancellationToken);

            return id;
        }

        /// <summary>Counts the credit log rows, so a test can prove a refusal wrote nothing.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<int> CountCreditLogsAsync(
            NpgsqlConnection connection,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from credit_logs",
                connection);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        /// <summary>
        /// Plants one user log row directly, and returns its identifier.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="userId">Account the row is about, or null for an unknown-account attempt.</param>
        /// <param name="recordType">Which kind of event it records.</param>
        /// <param name="isSuccess">Whether the attempt worked.</param>
        /// <param name="description">Stored English sentence.</param>
        /// <param name="createdAt">Creation instant, so an ordering or a range can be pinned.</param>
        /// <param name="ip">Address the event came from, or null.</param>
        /// <param name="isp">Provider, or null.</param>
        /// <param name="countryCode">Upper-case country, or null.</param>
        /// <param name="userAgent">User agent, or null.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> The production write path stamps <c>created_at</c> with
        /// the request clock, so a test that has to pin rows to chosen instants - or to the same
        /// instant, to exercise the identifier tie-break - cannot reach them through the API. The
        /// statement names the table and its columns, never an entity or a context, which is the
        /// rule the connection and credit log fixtures follow too.
        /// </remarks>
        public static async Task<Guid> PlantUserLogAsync(
            NpgsqlConnection connection,
            Guid? userId,
            UserLogRecordType recordType,
            bool isSuccess,
            string description,
            DateTimeOffset createdAt,
            string? ip = "203.0.113.9",
            string? isp = "Example ISP",
            string? countryCode = "DE",
            string? userAgent = "Mozilla/5.0 (Test)",
            CancellationToken cancellationToken = default)
        {
            var id = Guid.NewGuid();

            await using var command = new NpgsqlCommand(
                "insert into user_logs " +
                "(id, user_id, record_type, is_success, description, ip, isp, country_code, " +
                "user_agent, created_at, updated_at) " +
                "values (@id, @user_id, @record_type, @is_success, @description, @ip, @isp, " +
                "@country_code, @user_agent, @created_at, @created_at)",
                connection);

            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("user_id", (object?)userId ?? DBNull.Value);
            command.Parameters.AddWithValue("record_type", (short)recordType);
            command.Parameters.AddWithValue("is_success", isSuccess);
            command.Parameters.AddWithValue("description", description);
            command.Parameters.AddWithValue("ip", (object?)ip ?? DBNull.Value);
            command.Parameters.AddWithValue("isp", (object?)isp ?? DBNull.Value);
            command.Parameters.AddWithValue("country_code", (object?)countryCode ?? DBNull.Value);
            command.Parameters.AddWithValue("user_agent", (object?)userAgent ?? DBNull.Value);
            command.Parameters.AddWithValue("created_at", createdAt);

            await command.ExecuteNonQueryAsync(cancellationToken);

            return id;
        }

        /// <summary>Counts the user log rows, so a test can prove a refusal wrote nothing.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<int> CountUserLogsAsync(
            NpgsqlConnection connection,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from user_logs",
                connection);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        /// <summary>
        /// Plants API request failure rows through the Core repository, in one save.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="failures">Rows to stage, in the order they are given.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// <b>The repository is the only writer this capability has.</b> There is no production
        /// write path, so a test plants rows the same way the Development seeder does:
        /// <c>AddRangeAsync</c> stages them and one <see cref="IUnitOfWork.SaveChangesAsync"/>
        /// commits them. No persistence type is named here, which is the rule every helper in this
        /// class follows.
        /// </para>
        /// <para>
        /// <b>One save stamps one instant.</b> The audit columns come from the host's clock, so all
        /// rows in one call share <c>created_at</c> - which is exactly the case the identifier
        /// tie-break exists for. A test that needs two instants advances the fixture's
        /// <c>FakeTimeProvider</c> and plants again.
        /// </para>
        /// </remarks>
        public static async Task PlantApiRequestFailuresAsync(
            IServiceProvider services,
            IReadOnlyList<NewApiRequestFailure> failures,
            CancellationToken cancellationToken = default)
        {
            var repository = services.GetRequiredService<IApiRequestFailureRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            await repository.AddRangeAsync(failures, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// Plants stream problem rows through the Core repository, in one save.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="problems">Rows to stage, in the order they are given.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// <b>The repository is the staging point; the production write path is the service.</b>
        /// This capability's only production writer is <c>IStreamProblemService.RecordAsync</c>,
        /// which stages through the same repository and commits; planting through
        /// <see cref="IStreamProblemRepository.AddAsync"/> plus one save is the same insert intent
        /// without the service's message rules, which the tests that care about them exercise
        /// directly.
        /// </para>
        /// <para>
        /// <b>One save stamps one instant.</b> The audit columns come from the host's clock, so all
        /// rows in one call share <c>created_at</c> - which is exactly the case the identifier
        /// tie-break exists for. A test that needs two instants advances the fixture's
        /// <c>FakeTimeProvider</c> and plants again.
        /// </para>
        /// </remarks>
        public static async Task PlantStreamProblemsAsync(
            IServiceProvider services,
            IReadOnlyList<NewStreamProblem> problems,
            CancellationToken cancellationToken = default)
        {
            var repository = services.GetRequiredService<IStreamProblemRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            foreach (var problem in problems)
            {
                await repository.AddAsync(problem, cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// Plants MAG event rows through the Core repository, in one save.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="events">Resolved rows to stage, in the order they are given.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The identifiers the staged rows carry, in the order they were given.</returns>
        /// <remarks>
        /// <para>
        /// <b>The repository is the staging point; the production write path is the service.</b>
        /// This feature's only production writer is <c>IMagEventService.SendAsync</c>, which
        /// resolves the send rules and stages through the same repository. Planting through
        /// <see cref="IMagEventRepository.AddAsync"/> plus one save is the same insert intent
        /// without the rules, which the tests that care about them exercise through the endpoint.
        /// </para>
        /// <para>
        /// <b>One save stamps one instant.</b> The audit columns come from the host's clock, so all
        /// rows in one call share <c>created_at</c> - which is exactly the case the identifier
        /// tie-break exists for. A test that needs two instants advances the fixture's
        /// <c>FakeTimeProvider</c> and plants again.
        /// </para>
        /// </remarks>
        public static async Task<IReadOnlyList<Guid>> PlantMagEventsAsync(
            IServiceProvider services,
            IReadOnlyList<MagEventWrite> events,
            CancellationToken cancellationToken = default)
        {
            var repository = services.GetRequiredService<IMagEventRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var ids = new List<Guid>(events.Count);

            foreach (var magEvent in events)
            {
                ids.Add(await repository.AddAsync(magEvent, cancellationToken));
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ids;
        }

        /// <summary>Counts the MAG event rows, so a test can prove a refusal wrote nothing.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<int> CountMagEventsAsync(
            NpgsqlConnection connection,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from mag_events",
                connection);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        /// <summary>
        /// Plants one ticket and, when asked, its first message through the Core repository, in
        /// one save.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="userId">Account that opens the conversation.</param>
        /// <param name="subject">Subject line the row is filed under.</param>
        /// <param name="firstMessage">Opening message, or null for an empty thread.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier of the staged ticket.</returns>
        /// <remarks>
        /// The production write path for a conversation is <c>ITicketService.CreateAsync</c>, which
        /// carries the create endpoint's subject rules. This helper stages the same rows the same
        /// way the service does - one save - but names them directly, so a test can plant a
        /// conversation into any account without a signed-in visitor of that account, and can
        /// leave the thread empty to prove the <c>lastReplyAt</c> fallback.
        /// </remarks>
        public static async Task<Guid> PlantTicketAsync(
            IServiceProvider services,
            Guid userId,
            string subject,
            string? firstMessage = null,
            CancellationToken cancellationToken = default)
        {
            var tickets = services.GetRequiredService<ITicketRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await tickets.AddAsync(
                new NewTicket { UserId = userId, Subject = subject },
                cancellationToken);

            if (firstMessage is not null)
            {
                await tickets.AddReplyAsync(
                    new NewTicketReply
                    {
                        TicketId = id,
                        AuthorId = userId,
                        Message = firstMessage,
                        IsAdminReply = false
                    },
                    cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        /// <summary>
        /// Stages <paramref name="count"/> messages of one side into an existing conversation and
        /// commits them in one save, so a test can reach the thread bound without spending one
        /// request per message.
        /// </summary>
        /// <param name="services">Provider of one request scope.</param>
        /// <param name="ticketId">Conversation the messages are written into.</param>
        /// <param name="count">How many messages to stage.</param>
        /// <param name="authorId">Account the messages name as their author.</param>
        /// <param name="isAdminReply">Whether the operator wrote them rather than the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// The production write path is <c>ITicketService.ReplyAsync</c>, which carries the bound
        /// this helper exists to approach: a test that planted the last allowed message over HTTP
        /// would spend five hundred requests to prove the five hundred and first is refused. The
        /// rows are staged through the same <see cref="ITicketRepository"/> the service stages with
        /// and committed once, so the whole thread shares one instant - the audit columns are the
        /// context's.
        /// </remarks>
        public static async Task PlantTicketRepliesAsync(
            IServiceProvider services,
            Guid ticketId,
            int count,
            Guid authorId,
            bool isAdminReply = false,
            CancellationToken cancellationToken = default)
        {
            var tickets = services.GetRequiredService<ITicketRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            for (var index = 0; index < count; index++)
            {
                await tickets.AddReplyAsync(
                    new NewTicketReply
                    {
                        TicketId = ticketId,
                        AuthorId = authorId,
                        Message = $"planted message {index + 1}",
                        IsAdminReply = isAdminReply
                    },
                    cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// Installs a trigger that refuses every user log insert, so a test can force the audit
        /// write to fail while the audited operation succeeds.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name of the trigger, so it can be dropped afterwards.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>The only way to prove the write path fails open from outside.</b> The log row is
        /// written by the flow that already committed its business change, so the interesting
        /// failure is one the database raises on the log insert alone. A trigger is that failure,
        /// and it is installed under a name the test controls so it can be dropped in a
        /// <c>finally</c>.
        /// </remarks>
        public static async Task InstallUserLogFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"create or replace function {triggerName}_fn() returns trigger as $$ " +
                "begin " +
                "raise exception 'forced user log failure'; " +
                "end; $$ language plpgsql; " +
                $"drop trigger if exists {triggerName} on user_logs; " +
                $"create trigger {triggerName} before insert on user_logs " +
                $"for each row execute function {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Removes a trigger installed by <see cref="InstallUserLogFailureTriggerAsync"/>.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name the trigger was installed under.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task DropUserLogFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"drop trigger if exists {triggerName} on user_logs; " +
                $"drop function if exists {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>
        /// Installs a trigger that makes every insert into <c>pending_changes</c> fail with the
        /// unique-index refusal the staging race produces, so a test can exercise the branch
        /// that answers "a code is already waiting" without needing a genuine simultaneous
        /// request.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name of the trigger, so it can be dropped afterwards.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>The race is otherwise not reachable from a test.</b> Two requests have to pass the
        /// repository's read before either one saves, and an HTTP test cannot hold that window
        /// open. The trigger raises the same SQLSTATE the unique index raises and names the same
        /// constraint, so the service takes the exact branch a real loser takes - and the
        /// response the test sees is the one production gives. The constraint name mirrors
        /// <c>PendingChangeService.PendingChangeIndexName</c>
        /// (<c>Fluxy.Application/Users/Services/PendingChangeService.cs</c>, a private const),
        /// spelled out here because the fixture is SQL.
        /// </remarks>
        public static async Task InstallPendingChangeRaceTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"create or replace function {triggerName}_fn() returns trigger as $$ " +
                "begin " +
                "raise exception using errcode = '23505', " +
                "constraint = 'IX_pending_changes_user_id', " +
                "message = 'forced staging race'; " +
                "end; $$ language plpgsql; " +
                $"drop trigger if exists {triggerName} on pending_changes; " +
                $"create trigger {triggerName} before insert on pending_changes " +
                $"for each row execute function {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Removes a trigger installed by <see cref="InstallPendingChangeRaceTriggerAsync"/>.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name the trigger was installed under.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task DropPendingChangeRaceTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"drop trigger if exists {triggerName} on pending_changes; " +
                $"drop function if exists {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>
        /// Installs a trigger that refuses every credit log insert, so a test can force the save to
        /// fail after a balance change was staged.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name of the trigger, so it can be dropped afterwards.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>The only way to prove atomicity from outside.</b> The balance change and its log row
        /// are staged in one save, so the interesting failure is one the database raises between
        /// staging and committing. A trigger is that failure, and it is installed under a name the
        /// test controls so it can be dropped in a <c>finally</c>.
        /// </remarks>
        public static async Task InstallCreditLogFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"create or replace function {triggerName}_fn() returns trigger as $$ " +
                "begin " +
                "raise exception 'forced credit log failure'; " +
                "end; $$ language plpgsql; " +
                $"drop trigger if exists {triggerName} on credit_logs; " +
                $"create trigger {triggerName} before insert on credit_logs " +
                $"for each row execute function {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Removes a trigger installed by <see cref="InstallCreditLogFailureTriggerAsync"/>.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name the trigger was installed under.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task DropCreditLogFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"drop trigger if exists {triggerName} on credit_logs; " +
                $"drop function if exists {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>
        /// Reads the refresh-owned columns of one guide source directly.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="sourceId">Source whose columns are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The legacy raw guide column, the last refresh moment and both audit stamps. The admin
        /// read deliberately projects the raw guide away and no Core read returns the raw column,
        /// so a test that asserts what the cleanup cleared reads the table directly.
        /// </returns>
        /// <remarks>
        /// <b>A deliberate SQL fixture, read-only.</b> The statement names the table and its
        /// columns, never an entity or a context, which is the rule every fixture in this class
        /// follows.
        /// </remarks>
        public static async Task<(string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)> ReadEpgSourceRefreshColumnsAsync(
            NpgsqlConnection connection,
            Guid sourceId,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select raw_data, last_epg_updated_at, created_at, updated_at " +
                "from epg_sources where id = @id",
                connection);

            command.Parameters.AddWithValue("id", sourceId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            Assert.True(await reader.ReadAsync(cancellationToken), "No guide source with that id.");

            return (
                reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetFieldValue<DateTimeOffset>(3));
        }

        /// <summary>
        /// Seeds or clears the legacy raw guide column on one source directly.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="sourceId">Source whose legacy column is written.</param>
        /// <param name="rawData">Legacy value, or null to leave the column empty.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> The refresher no longer writes <c>raw_data</c>, so a
        /// test that proves successful replacement or sweep cleanup clears an old legacy value
        /// has to plant that value directly first. Only the legacy column is touched, never an
        /// audit stamp or timestamp.
        /// </remarks>
        public static async Task SetEpgSourceRawDataAsync(
            NpgsqlConnection connection,
            Guid sourceId,
            string? rawData,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "update epg_sources set raw_data = @raw_data where id = @id",
                connection);

            command.Parameters.AddWithValue("raw_data", (object?)rawData ?? DBNull.Value);
            command.Parameters.AddWithValue("id", sourceId);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>
        /// Moves a guide source's audit stamps into the past, so a replacement has something to
        /// move them forward from.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="sourceId">Source whose audit stamps are aged.</param>
        /// <param name="stamp">Instant both audit columns are set to.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>A deliberate SQL fixture.</b> The audit columns are stamped by the context and are
        /// not writable through any service; a test that wants to prove a refresh moved
        /// <c>updated_at</c> without moving <c>created_at</c> has to place the row in the past
        /// first.
        /// </remarks>
        public static async Task AgeEpgSourceAsync(
            NpgsqlConnection connection,
            Guid sourceId,
            DateTimeOffset stamp,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "update epg_sources set created_at = @stamp, updated_at = @stamp where id = @id",
                connection);

            command.Parameters.AddWithValue("stamp", stamp);
            command.Parameters.AddWithValue("id", sourceId);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>
        /// Counts the programme rows filed under one guide source.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="sourceId">Source whose rows are counted.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task<int> CountEpgDataAsync(
            NpgsqlConnection connection,
            Guid sourceId,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from epg_data where source_id = @source_id",
                connection);

            command.Parameters.AddWithValue("source_id", sourceId);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        /// <summary>
        /// Installs a trigger that refuses an <c>epg_data</c> insert carrying the sentinel title,
        /// so a test can force a snapshot replacement to fail midway and prove the rollback.
        /// </summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name of the trigger, so it can be dropped afterwards.</param>
        /// <param name="sentinelTitle">Title that triggers the refusal.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <b>The only way to prove the atomic replace from outside.</b> The delete of the old
        /// rows, the inserts and the source update share one transaction, so the interesting
        /// failure is one the database raises on an insert. A trigger is that failure, and it is
        /// installed under a name the test controls so it can be dropped in a <c>finally</c>.
        /// </remarks>
        public static async Task InstallEpgDataFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            string sentinelTitle,
            CancellationToken cancellationToken = default)
        {
            var escaped = sentinelTitle.Replace("'", "''", StringComparison.Ordinal);

            await using var command = new NpgsqlCommand(
                $"create or replace function {triggerName}_fn() returns trigger as $$ " +
                "begin " +
                $"if NEW.title = '{escaped}' then " +
                "raise exception 'forced epg data failure'; " +
                "end if; " +
                "return NEW; " +
                "end; $$ language plpgsql; " +
                $"drop trigger if exists {triggerName} on epg_data; " +
                $"create trigger {triggerName} before insert on epg_data " +
                $"for each row execute function {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Removes a trigger installed by <see cref="InstallEpgDataFailureTriggerAsync"/>.</summary>
        /// <param name="connection">Open connection to the test database.</param>
        /// <param name="triggerName">Name the trigger was installed under.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public static async Task DropEpgDataFailureTriggerAsync(
            NpgsqlConnection connection,
            string triggerName,
            CancellationToken cancellationToken = default)
        {
            await using var command = new NpgsqlCommand(
                $"drop trigger if exists {triggerName} on epg_data; " +
                $"drop function if exists {triggerName}_fn();",
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
