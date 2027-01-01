using System.Net;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Authentication.Services;
using Fluxy.Application.Authentication.Utils;
using Fluxy.Application.Backups.Services;
using Fluxy.Application.Blacklists.Services;
using Fluxy.Application.Content.Services;
using Fluxy.Application.Email.Options;
using Fluxy.Application.Epg.Services;
using Fluxy.Application.Epg.Utils;
using Fluxy.Application.Email.Services;
using Fluxy.Application.PlayerApi.Services;
using Fluxy.Application.Playlists.Services;
using Fluxy.Application.Portal.Services;
using Fluxy.Application.PublicAccess.Services;
using Fluxy.Application.Requests.Services;
using Fluxy.Application.Security.Options;
using Fluxy.Application.Security.Services;
using Fluxy.Application.Servers.Options;
using Fluxy.Application.Servers.Services;
using Fluxy.Application.Servers.Utils;
using Fluxy.Application.Series.Services;
using Fluxy.Application.Settings.Services;
using Fluxy.Application.Streaming.Services;
using Fluxy.Application.Streams.Services;
using Fluxy.Application.Subscriptions.Services;
using Fluxy.Application.Tickets.Services;
using Fluxy.Application.Transcoding.Services;
using Fluxy.Application.Users.Options;
using Fluxy.Application.Users.Services;
using Fluxy.Application.Vod.Services;
using Fluxy.Core.Archive.Interfaces;
using Fluxy.Core.Authentication.Interfaces;
using Fluxy.Core.Authentication.Options;
using Fluxy.Core.Backups.Interfaces;
using Fluxy.Core.Blacklists.Interfaces;
using Fluxy.Core.Content.Interfaces;
using Fluxy.Core.Email.Interfaces;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Options;
using Fluxy.Core.PlayerApi.Interfaces;
using Fluxy.Core.Playlists.Interfaces;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Options;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Servers.Interfaces;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Tickets.Interfaces;
using Fluxy.Core.Transcoding.Interfaces;
using Fluxy.Core.Users.Interfaces;
using Fluxy.Core.Vod.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.Application
{
    /// <summary>
    /// Registration helpers for the application layer. Keeping them here means the API layer
    /// wires services without knowing which concrete implementations exist.
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Registers the services of this layer.
        /// </summary>
        /// <param name="services">Service collection to register the services in.</param>
        /// <param name="configuration">
        /// Configuration the options types are bound from. Optional, so the layer can be wired
        /// without a configuration source during a unit test.
        /// </param>
        /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
        public static IServiceCollection AddApplicationServices(
            this IServiceCollection services,
            IConfiguration? configuration = null)
        {
            // Deployment options of the local ffmpeg foundation. Program replaces this instance
            // with the resolved one whose OutputRoot is absolute against the API content root.
            services.AddSingleton(_ => new Fluxy.Core.Streaming.Options.StreamingOptions());

            services.AddScoped<IUserSeeder, DefaultUserSeeder>();
            services.AddScoped<IRegistrationService, RegistrationService>();
            services.AddScoped<IAccessChecker, AccessChecker>();

            // Both are scoped for the reason every service that reads and writes through the
            // context is: a DbContext is not safe to share between requests.
            services.AddScoped<IProfileService, ProfileService>();
            services.AddScoped<IPasswordResetService, PasswordResetService>();

            // The admin's view of the same rows: it reads and writes through the context like
            // every scoped service here, and ends sessions through the token service because a
            // blocked account or a changed password takes them with it.
            services.AddScoped<IUserAdminService, UserAdminService>();

            // The collective operations over the same rows. Its own service, because a bulk
            // request names a set and answers with an entry per row, and a client asking for
            // it must not have to know which single-row method it is built on.
            services.AddScoped<IUserBulkService, UserBulkService>();

            // The groups those accounts belong to are their own resource, with rules that have
            // no counterpart on an account row - a base group that may only be renamed, a group
            // with members that may not be deleted - so they are their own service rather than
            // extra methods on the one above.
            services.AddScoped<IUserGroupService, UserGroupService>();

            // The categories content is filed under are their own resource, with rules that
            // have no counterpart on an account or a group - a name unique within one kind of
            // content, an order rewritten wholesale by one request - so they are their own
            // service rather than extra methods on either of the two above.
            services.AddScoped<IContentCategoryService, ContentCategoryService>();

            // Bouquets package all four kinds of content, so they belong beside the categories
            // rather than inside any one of the four content services: their rules are about
            // packages (a name unique for the installation without regard to case, an order per
            // kind, a delete refused while anything is inside) and no content service could own
            // them without answering "which kind?" on every call.
            services.AddScoped<IBouquetService, BouquetService>();

            // The mass source replacement reaches four playback tables at once. Its own
            // service because the rules are about the run rather than about any one aggregate:
            // the same two strings, the same per-entity refusal and one save over all of them.
            services.AddScoped<ISourceReplacementService, SourceReplacementService>();

            // The streams filed under those categories are their own resource again, for the
            // same reason three times over: a stream has rules no category has - the type
            // owns the payload it may carry, a position is read rather than claimed - and a
            // service carrying both would answer "whose row?" for every call. Scoped because
            // it reads and writes through the context, like every other service here.
            services.AddScoped<IVideoStreamService, VideoStreamService>();

            // The collective operations over the same rows. Its own service for the reason
            // IUserBulkService gives: a bulk request names a set and answers with an entry per
            // row, and a client asking for that must not have to know which single-row method
            // it is built on.
            services.AddScoped<IVideoStreamBulkService, VideoStreamBulkService>();

            // A playlist import is collective in the same way - one request, one report with an
            // entry per line - but its input is a file rather than a set of identifiers, so it
            // is a service of its own beside the bulk one. It reuses the shared stream rules
            // rather than restating them.
            services.AddScoped<IVideoStreamImportService, VideoStreamImportService>();

            // Audio streams are their own aggregate with the same three services and the same
            // shape. They are separate types rather than a generic stream service because the
            // two resources differ in their payload: a video stream's kind decides which list
            // it carries, while an audio stream has one list whatever its kind. A shared
            // abstraction would have to be told which of those two rules it is following.
            services.AddScoped<IAudioStreamService, AudioStreamService>();
            services.AddScoped<IAudioStreamBulkService, AudioStreamBulkService>();
            services.AddScoped<IAudioStreamImportService, AudioStreamImportService>();

            // The on-demand catalogue is its own aggregate: an item shares no field and no
            // rule with a live stream, and it carries metadata a stream has no place for.
            // The import is collective and reuses the playlist reader, but keeps its own
            // service for the reason the stream import does - one file, one report.
            services.AddScoped<IVodService, VodService>();
            services.AddScoped<IVodBulkService, VodBulkService>();
            services.AddScoped<IVodImportService, VodImportService>();

            // The transcoding surface is stateless: it answers the same five formats and the
            // same "not configured" until an encoder arrives, so one instance is enough.
            services.AddSingleton<IVodTranscodeService, VodTranscodeService>();

            // The series catalogue is its own aggregate again: a series carries a body of
            // metadata no stream has, and its episodes are a second resource filed under it.
            // The season service is separate from the episode one because its request is a
            // folder rather than one row, and the bulk services follow the same split every
            // other resource here uses.
            services.AddScoped<ISeriesService, SeriesService>();
            services.AddScoped<ISeriesBulkService, SeriesBulkService>();
            services.AddScoped<IEpisodeService, EpisodeService>();
            services.AddScoped<IResellerEpisodeService, ResellerEpisodeService>();
            services.AddScoped<IEpisodeBulkService, EpisodeBulkService>();
            services.AddScoped<ISeasonService, SeasonService>();

            // The episode transcoder is stateless for the same reason the on-demand one is.
            services.AddSingleton<IEpisodeTranscodeService, EpisodeTranscodeService>();

            // The guide sources are the operator's side of the programme guide: where a
            // schedule is fetched from and how much of it is kept. The programme rows are written
            // by the guide refresher below; raw guide data is not stored and the legacy column is
            // cleared by the refresher's sweep cleanup. This service stays scoped only because
            // it reads and writes through the context.
            services.AddScoped<IEpgSourceService, EpgSourceService>();

            // The public guide is a scoped read: it composes the playlist's access facts against
            // the request clock and asks the cache, whose Redis implementation is the singleton.
            services.AddScoped<IEpgGuideService, EpgGuideService>();

            // The shared XMLTV channel-id resolver. Singleton because the memo is process-wide
            // and the values are deterministic; a per-request memo would never hit.
            services.AddSingleton<IEpgChannelIdResolver, EpgChannelIdResolver>();

            // The guide fetcher leaves the process, so it is a singleton with a named client
            // whose primary handler is configured here: redirects and cookies are off and the
            // handler performs no automatic decompression (the archive reader decides by magic
            // bytes). The client timeout is infinite because the per-request deadline lives in
            // the fetcher, scheduled against the injected clock.
            services.AddHttpClient(
                    nameof(HttpEpgSourceFetcher),
                    client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    AutomaticDecompression = DecompressionMethods.None
                });
            services.AddSingleton<IEpgSourceFetcher, HttpEpgSourceFetcher>();

            // The sweep gate and the scope factory are shared by every tick and every manual
            // reload, so the service is a singleton; it holds no DbContext and opens a scope per
            // sweep. The Core interface forwards to this same instance rather than registering a
            // second one: two instances would mean two gates and two sweeps could interleave.
            services.AddSingleton<EpgRefreshService>();
            services.AddSingleton<IEpgRefreshService>(
                provider => provider.GetRequiredService<EpgRefreshService>());

            // The tariff plans are the pricing side of a subscription: a price with a length and
            // a delivery shape, plus the two relations it only points at - the groups it may be
            // sold to and the bouquets it delivers. They belong beside the bouquets rather than
            // inside them, because a plan owns rules no bouquet has (a trial ceiling, a minimum
            // delivery shape) and a bouquet has no price at all.
            services.AddScoped<ITariffPlanService, TariffPlanService>();

            // The subscription is the row a plan is sold *as*: the owner, the services, the
            // access parameters and the expiry. It belongs beside the plans for the reason the
            // plans belong beside the bouquets - it points at them - and it is its own service
            // because a subscription owns rules no plan has (which service may be attached, how
            // the expiry is computed, which fields a plan makes dormant).
            services.AddScoped<ISubscriptionService, SubscriptionService>();

            // The collective operations over those rows. Its own service for the reason
            // IUserBulkService gives: a bulk request names a set and answers with an entry per
            // row, and a client asking for that must not have to know which single-row method it
            // is built on.
            services.AddScoped<ISubscriptionBulkService, SubscriptionBulkService>();

            // The reseller's own reading and writing of the subscriptions it issued: narrowed to
            // that caller's rows and priced against that caller's balance. Its own service rather
            // than methods on the admin one because every operation here is scoped to one issuer
            // and spends credit the admin path never pays, and its own bulk service for the
            // allowlist the admin bulk service does not have.
            services.AddScoped<IResellerSubscriptionService, ResellerSubscriptionService>();
            services.AddScoped<IResellerSubscriptionBulkService, ResellerSubscriptionBulkService>();

            // The log of the connections made under those subscriptions: read-only, plus the one
            // whole-table clear. It is its own service rather than a method on the subscription
            // one because a connection is not the subscription - it is what was watched under it -
            // and this pass has no write path at all: the relaying process owns the capture.
            services.AddScoped<IConnectionLogService, ConnectionLogService>();

            // The MAG event journal: the one send path plus the two whole-table reads. It is its
            // own service because an event belongs to a subscription's device and carries rules no
            // subscription write has - which operation needs a message, what a message must parse
            // as, and which flag the server forces.
            services.AddScoped<IMagEventService, MagEventService>();

            // The reseller dashboard: the balance, the live and issued figures, and the two short
            // preview lists beneath them. Scoped for the reason every service here is - it reads
            // through the request-scoped repositories - and its own service rather than a method
            // on the subscription one, because the answer is about the reseller's account as a
            // whole rather than about any single subscription row.
            services.AddScoped<IResellerDashboardService, ResellerDashboardService>();

            // The client cabinet's reads: the account's own dashboard, subscriptions, sellable
            // plans, logs and the active catalogue. Each is scoped because it reads through the
            // request's repositories, and each narrows its own read to the token subject or to
            // the active side of the catalogue so no caller can widen it.
            services.AddScoped<IClientDashboardService, ClientDashboardService>();
            services.AddScoped<IClientSubscriptionService, ClientSubscriptionService>();
            services.AddScoped<IClientTariffPlanService, ClientTariffPlanService>();
            services.AddScoped<IClientSeriesService, ClientSeriesService>();
            services.AddScoped<IClientEpisodeService, ClientEpisodeService>();
            services.AddScoped<IClientBouquetService, ClientBouquetService>();

            // The audit trail of reseller credit: read, plus the one whole-table clear. Entries
            // are written by the account service in the same save as the balance they explain, so
            // this service has no write path at all - only a reader and the wipe.
            services.AddScoped<ICreditLogService, CreditLogService>();

            // The user audit log: one write path every flow may call, plus the reader and the
            // wipe. It is scoped because it reads and writes through the context, and because
            // the GeoIP memo it shares describes one request.
            services.AddScoped<IUserLogService, UserLogService>();

            // Trial rows for the connection log, in Development only and only into an empty table.
            // It reads its prerequisites through Core repositories because the rows must name real
            // subscriptions and streams - the foreign key refuses an invented one - and it is
            // gated on IHostEnvironment so the Testing host that runs the integration suite is a
            // no-op rather than a second seeder the fixtures would have to undo.
            services.AddScoped<IConnectionLogSeeder, DevelopmentConnectionLogSeeder>();

            // The log of refused public-API requests: read-only, plus the one whole-table clear.
            // It is its own service rather than a method on a subscription or blacklist one because
            // a refusal names facts from several domains, and this pass has no write path at all:
            // the future public API will own the capture.
            services.AddScoped<IApiRequestFailureService, ApiRequestFailureService>();

            // The production capture path for refused public-API requests: best-effort, never
            // turns a neutral 404 into a 500, and the only production writer of that journal.
            services.AddScoped<IApiRequestFailureRecorder, ApiRequestFailureRecorder>();

            // The shared public-API guard and its collaborators. All scoped because they read
            // through the request-scoped repositories and the unit of work; the window store and
            // the firewall adapter behind them are singletons.
            services.AddScoped<IPublicApiAccessResolver, PublicApiAccessResolver>();
            services.AddScoped<IPublicApiThrottleService, PublicApiThrottleService>();
            services.AddScoped<IPublicApiBanService, PublicApiBanService>();
            services.AddScoped<IPublicApiFirewallService, PublicApiFirewallService>();
            services.AddScoped<IPublicApiGuard, PublicApiGuard>();

            // The public Player API composer: resolved per request because it reads through the
            // request-scoped repositories and writes through the singleton Redis cache.
            services.AddScoped<IPlayerApiService, PlayerApiService>();

            // The public playlist composer: resolved per request because it reads the
            // subscription and content through the request-scoped repositories and renders
            // through the singleton Redis cache.
            services.AddScoped<IPlaylistService, PlaylistService>();

            // The Stalker portal protocol service: handshake and token state through the singleton
            // Redis session store, content and policy through the request-scoped repositories.
            services.AddScoped<IPortalService, PortalService>();

            // The on-demand stream relay: the registry is a process-wide singleton because reset
            // cancels the tokens of live relays that belong to other requests; the services that
            // read through repositories, open rows, and run the relay are scoped like every other
            // request-bound service. The named client leaves redirects to the bounded manual
            // policy, stores no cookies, performs no decompression, and has no body timeout: the
            // per-source response-headers timeout lives in the source helper.
            services.AddSingleton<IActiveRelayRegistry, ActiveRelayRegistry>();
            services.AddScoped<IRelayConnectionService, RelayConnectionService>();
            services.AddScoped<ISubscriptionConnectionResetService, SubscriptionConnectionResetService>();
            services.AddScoped<StreamRelaySources>();
            services.AddScoped<IStreamRelayService, StreamRelayService>();

            // P3b local ffmpeg foundation: the production runner has no no-op substitute; tests
            // replace IStreamProcessRunner with a fake. The supervisor, HLS registry, transcode
            // coordinator and archive no-op hook are process-wide singletons; their hosted
            // wrappers are registered by Program.
            services.AddSingleton<IStreamProcessRunner, LocalStreamProcessRunner>();
            services.AddSingleton<StreamOutputStore>();
            services.AddSingleton<ArchiveOutputStore>();
            services.AddScoped<ArchiveBucketPolicy>();
            services.AddSingleton<ArchiveRecordingComposer>();
            services.AddSingleton<ArchiveRecorderSupervisor>();
            services.AddSingleton<IArchiveRecordingHook, ArchiveRecordingHook>();
            services.AddSingleton<ArchiveRetentionService>();
            services.AddSingleton<ArchiveRetentionSweeper>();
            services.AddSingleton<ArchiveRecordingHostedService>();
            services.AddScoped<ITimeshiftService, TimeshiftService>();
            services.AddSingleton<IHlsSessionRegistry, HlsSessionRegistry>();
            services.AddSingleton<HlsSessionSweeper>();
            services.AddSingleton<StreamProcessSupervisor>();
            services.AddSingleton<IStreamProcessSupervisor>(
                provider => provider.GetRequiredService<StreamProcessSupervisor>());
            services.AddScoped<StreamProcessSpecBuilder>();
            services.AddScoped<IGeneratedStreamService, GeneratedStreamService>();
            services.AddSingleton<TranscodeJobCoordinator>();
            services.AddSingleton<TranscodeJobExecutor>();
            services.AddSingleton<ITranscodeSourceAcquirer, TranscodeSourceAcquirer>();
            services.AddHttpClient(
                    "TranscodeSource",
                    client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    AutomaticDecompression = DecompressionMethods.None
                });
            services.AddHttpClient(
                    RelayLimits.HttpClientName,
                    client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    AutomaticDecompression = DecompressionMethods.None
                });

            // Trial rows for that log, in Development only and only into an empty table. It needs no
            // prerequisite of the installation - every column is a snapshot and no foreign key
            // points out of the table - and it is gated on IHostEnvironment so the Testing host that
            // runs the integration suite is a no-op.
            services.AddScoped<IApiRequestFailureSeeder, DevelopmentApiRequestFailureSeeder>();

            // The journal of problems the stream producer reports: read, plus the one whole-table
            // clear and the one record path the producer will call. It is its own service because a
            // problem belongs to a stream and carries rules no stream write has - a trimmed,
            // non-blank message cut to its column - and writing the row is the whole operation, so
            // its failure is not swallowed the way the audit log's is.
            services.AddScoped<IStreamProblemService, StreamProblemService>();

            // Trial rows for that journal, in Development only and only into an empty table. The
            // stream is a real foreign key, so it reads the streams through the Core repository and
            // never invents one - the shape the connection log's seeder follows.
            services.AddScoped<IStreamProblemSeeder, DevelopmentStreamProblemSeeder>();

            // The support tickets: the account's own queue and the operator's. It is its own
            // service because one conversation carries rules no journal has - which side of it a
            // caller is on, which flag a message raises, when a thread refuses another message,
            // and which lifecycle transition is admitted. Scoped because it reads and writes
            // through the context, and the clock it stamps read marks from is the request's.
            services.AddScoped<ITicketService, TicketService>();

            // The three access-control blacklists: one resource behind two permissions and
            // three menu entries. It is its own service because an entry has rules none of the
            // resources above has - a value unique within its list, an address parsed as an
            // address - and a service carrying those plus a subscription's would answer
            // "whose row?" on every call.
            services.AddScoped<IBlacklistEntryService, BlacklistEntryService>();

            // The ffmpeg profiles: a name plus a set of optional encoder options. It is its own
            // service because a profile has no content of its own - it is what the four content
            // rows point *at* - and its deletion is refused while any of them still does. The
            // options the content forms draw are a second read of the same rows behind a
            // different grant, which is why they are a method here rather than a second service.
            services.AddScoped<ITranscodingProfileService, TranscodingProfileService>();

            // The servers this installation relays through. One service, because the whole
            // resource is a single row with rules of its own - a unique name, an address parsed
            // as an address, three numeric sentinels - and the one write it refuses is the
            // deletion of the main row.
            services.AddScoped<IServerService, ServerService>();

            // What the machine says about itself, read once by the seeder below. Singleton
            // because the answer describes the process rather than a request: the address, the
            // port and the operating system cannot change between two calls in one run. It is
            // registered as its own service rather than as a value so that the integration
            // suite can replace it with a deterministic one.
            services.AddSingleton<IServerIdentityProvider, ServerIdentityProvider>();

            // The main server row, created on the first start and never touched afterwards.
            // Scoped like the user seeder, because it writes through the request-scoped
            // repository and unit of work.
            services.AddScoped<IServerSeeder, ServerSeeder>();

            // The dashboard reads the installation's aggregates and probes every server's
            // machine. Scoped because it reads through the request-scoped repositories; the
            // snapshot it builds is published through the cache, which is the singleton.
            services.AddScoped<IDashboardService, DashboardService>();

            // The statistics probe leaves the process, so it is a singleton with a named client
            // whose handler is where the two-second timeout lives. The contract names no
            // transport: a real agent protocol later replaces this class alone.
            //
            // It is registered under a key rather than under IServerStatsProbe because the
            // decorator below implements that contract too: an unkeyed registration of both would
            // leave the last one winning and the remote unreachable, and injecting
            // IServerStatsProbe into the decorator would ask the container to build it from
            // itself. The key is also the seam a test replaces to answer the non-main rows.
            services.AddKeyedSingleton<IServerStatsProbe, HttpServerStatsProbe>(
                SelfServerStatsProbe.RemoteKey);
            services.AddHttpClient(nameof(HttpServerStatsProbe), client =>
                client.Timeout = TimeSpan.FromSeconds(2));

            // This process's own statistics: processor time, working set, the volume under the
            // working directory and the network counters, all read locally. Singleton because the
            // processor and the network figures are deltas and the previous reading has to
            // survive between requests; it holds no DbContext, so a scope would buy nothing.
            services.AddSingleton<SelfServerStatsSampler>();

            // The main server is answered from the sampler above and every other server from the
            // remote probe, which is why the decorator is the IServerStatsProbe the dashboard
            // sees. The rule inside it is MainServer.IsMain(id), never the stored flag: the same
            // identifier the seeder and the delete refusal use, so a row edited by hand cannot
            // change which machine is described locally.
            services.AddSingleton<IServerStatsProbe, SelfServerStatsProbe>();

            // The installation-wide settings: one cached reading shared by every scope (the
            // reCAPTCHA check runs outside a request's own scope and needs it), and the two
            // services that read and write the rows behind an operator's grants.
            services.AddSingleton<ISettingsSnapshotProvider, SettingsSnapshotProvider>();
            services.AddScoped<ISettingsService, SettingsService>();
            services.AddScoped<IMagSettingsService, MagSettingsService>();

            // The two settings rows, created on the first start and never overwritten afterwards.
            // Scoped like the server seeder, because it writes through the request-scoped
            // repositories and unit of work.
            services.AddScoped<ISettingsSeeder, SettingsSeeder>();

            // The archives on the API host: one singleton, because the single-flight gate and the
            // directory it writes must be the same instance for every request and every scheduler
            // tick. It holds no DbContext; the migration and the settings read happen in scopes of
            // their own.
            services.AddSingleton<IBackupService, BackupService>();

            // The machinery of a change that waits for a code, shared by the profile change and
            // the password reset. Scoped, because it holds the unit of work of the request.
            services.AddScoped<PendingChangeService>();

            // The sign-in service is scoped because it reads and writes through the context.
            // The token service is scoped with it rather than shared, for the same reason: it
            // writes a row per issued token.
            services.AddScoped<IAuthenticationService, AuthenticationService>();
            services.AddScoped<ITokenService, JwtTokenService>();

            // The guard check runs on the sign-in and refresh paths, next to the context it
            // reads the allow lists through, so it lives in a scope like the services it serves.
            services.AddScoped<ILoginGuardService, LoginGuardService>();

            // Reads one page of the account's stored sessions, so it reads through the context
            // like every other scoped service here and shares the resolver the sign-in path uses.
            services.AddScoped<ISessionHistoryService, SessionHistoryService>();

            // The same in every respect: one read of the account's own rows, with the same
            // resolver placed over them. It is a separate service rather than a second method
            // on the history one because the two answer opposite questions - one lists tokens
            // so a rotation is visible, the other lists sessions so one can be ended - and a
            // caller that wanted one should not be handed the other's shape to dig through.
            services.AddScoped<IActiveSessionService, ActiveSessionService>();

            // The same rows seen from the operator's side of them, and the reason this is its
            // own service rather than a second method on either above: those two answer a
            // question about one account, taken from the token, and have no shape for the
            // question that matters here - which accounts of the installation are this
            // caller's business at all. That answer comes in as `granted` and is the same rule
            // the accounts list is scoped by, so a person who may see an account may see where
            // it was signed in from. It is the only one of the three that writes, and only ever
            // by ending a session.
            services.AddScoped<IAdminSessionHistoryService, AdminSessionHistoryService>();

            // The lookups of one request, kept so the same address is not looked up twice. The
            // three services that place addresses on a map share it, and it is scoped rather
            // than singleton: the answers describe the request being served.
            services.AddScoped<GeoIpMemo>();

            // The mailer is shared too. MailKit opens a connection per message, so there is no
            // connection to keep warm between requests.
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
            services.AddSingleton<IRecaptchaValidator, GoogleRecaptchaValidator>();

            // A single client for the reCAPTCHA check, whose handler is where a verification
            // service outage turns into a slow request rather than a failed one.
            services.AddHttpClient(nameof(GoogleRecaptchaValidator), client =>
                client.Timeout = TimeSpan.FromSeconds(10));

            // The clock is injected rather than read from DateTimeOffset so the code lifetime can
            // be exercised without waiting for a real window to pass.
            services.AddSingleton(TimeProvider.System);

            if (configuration is not null)
            {
                services.Configure<EmailOptions>(
                    configuration.GetSection(EmailOptions.SectionName));
                services.Configure<RecaptchaOptions>(
                    configuration.GetSection(RecaptchaOptions.SectionName));
                services.Configure<RegistrationOptions>(
                    configuration.GetSection(RegistrationOptions.SectionName));
                services.Configure<AuthenticationOptions>(
                    configuration.GetSection(AuthenticationOptions.SectionName));
                services.Configure<ServerStatsOptions>(
                    configuration.GetSection(ServerStatsOptions.SectionName));

                // The guide schedule and caps are deployment configuration rather than a
                // database setting. Every rule in EpgOptionsRules names the setting it is about,
                // and ValidateOnStart makes a bad value fail the boot rather than the first
                // tick an hour later.
                services.AddOptions<EpgOptions>()
                    .Bind(configuration.GetSection(EpgOptions.SectionName))
                    .ValidateOnStart();
                services.AddSingleton<
                    Microsoft.Extensions.Options.IValidateOptions<EpgOptions>,
                    EpgOptionsRules>();

                // The public-API guard's trusted proxies and firewall maintenance interval.
                services.AddOptions<PublicApiOptions>()
                    .Bind(configuration.GetSection(PublicApiOptions.SectionName));

                // The Stalker portal session lifetime (default 1440 minutes, sliding). Values
                // outside the safe range fail the boot rather than overflowing TimeSpan later.
                services.AddOptions<PortalOptions>()
                    .Bind(configuration.GetSection(PortalOptions.SectionName))
                    .Validate(
                        options => options.TokenTtlMinutes is >= PortalOptions.MinTokenTtlMinutes
                            and <= PortalOptions.MaxTokenTtlMinutes,
                        $"Portal:TokenTtlMinutes must be between {PortalOptions.MinTokenTtlMinutes} and {PortalOptions.MaxTokenTtlMinutes}.")
                    .ValidateOnStart();
            }

            return services;
        }

        /// <summary>
        /// Runs <see cref="IUserSeeder.SeedAsync"/>, <see cref="IServerSeeder.SeedAsync"/>,
        /// <see cref="ISettingsSeeder.SeedAsync"/>,
        /// <see cref="IConnectionLogSeeder.SeedAsync"/>,
        /// <see cref="IApiRequestFailureSeeder.SeedAsync"/> and
        /// <see cref="IStreamProblemSeeder.SeedAsync"/> in a scope of their own, so they can be
        /// called from the composition root without resolving anything there.
        /// </summary>
        /// <param name="services">Provider built by the host.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <remarks>
        /// <para>
        /// This is an explicit call rather than an <see cref="IHostedService"/> on purpose:
        /// hosted services start in registration order, so the web server could already accept
        /// requests while the schema is still missing. An awaited call runs before
        /// <c>app.Run()</c> and before the first request is served.
        /// </para>
        /// <para>
        /// The main server seeder runs **after** the user seeder, because the table it writes has
        /// to exist first, and it is idempotent - every later start finds the row and leaves it
        /// alone. It never throws, so a failed probe cannot stop the boot.
        /// </para>
        /// <para>
        /// The settings seeder runs after it for the same reason and primes the cached snapshot
        /// the reCAPTCHA check reads, so the first guest request after a boot already sees the
        /// stored settings rather than the built-in defaults for one window.
        /// </para>
        /// <para>
        /// The connection-log seeder runs after both because the schema and the first account
        /// are what it reads its prerequisites against - and because its own Development gate
        /// makes it a no-op everywhere else, including the Testing host the integration suite
        /// runs on.
        /// </para>
        /// <para>
        /// The API request failure seeder follows it and has the same Development gate. It reads
        /// nothing first: its rows are snapshots with no foreign key to satisfy.
        /// </para>
        /// <para>
        /// The stream problem seeder is last and has the same gate. Its rows name a real stream, so
        /// it reads the video streams the installation already has and skips when there is none.
        /// </para>
        /// </remarks>
        public static async Task SeedDatabaseAsync(
            this IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            await using var scope = services.CreateAsyncScope();

            var seeder = scope.ServiceProvider.GetRequiredService<IUserSeeder>();

            await seeder.SeedAsync(cancellationToken);

            var servers = scope.ServiceProvider.GetRequiredService<IServerSeeder>();

            await servers.SeedAsync(cancellationToken);

            var settings = scope.ServiceProvider.GetRequiredService<ISettingsSeeder>();

            await settings.SeedAsync(cancellationToken);

            var logs = scope.ServiceProvider.GetRequiredService<IConnectionLogSeeder>();

            await logs.SeedAsync(cancellationToken);

            var failures = scope.ServiceProvider.GetRequiredService<IApiRequestFailureSeeder>();

            await failures.SeedAsync(cancellationToken);

            var problems = scope.ServiceProvider.GetRequiredService<IStreamProblemSeeder>();

            await problems.SeedAsync(cancellationToken);
        }
    }
}
