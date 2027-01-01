using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fluxy.Application.Portal.Utils;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Models;
using Fluxy.Core.Portal.Options;
using Fluxy.Core.Portal.Outcomes;
using Fluxy.Core.Portal.Repositories;
using Fluxy.Core.Portal.Rows;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Settings.Enums;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Settings.ReadModels;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.Portal.Services
{
    /// <summary>
    /// The Stalker portal protocol service: no-oracle handshake, Redis token/session state,
    /// policy and STB enforcement, and the ITV/VOD/series/watchdog/stb action handlers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The endpoint shapes every authentication failure as <c>Authorization failed.</c> and every
    /// authenticated policy or STB denial as <c>Access denied.</c>; success bodies are Stalker
    /// <c>{"js": ...}</c> JSON. Tokens and Bearer values never enter logs or failure rows.
    /// </para>
    /// <para>
    /// Known-installation failures reuse the P0 failure reasons through the best-effort recorder;
    /// no new failure reason is introduced.
    /// </para>
    /// </remarks>
    public sealed class PortalService : IPortalService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly IOptions<PortalOptions> _options;
        private readonly IOptions<PublicApiOptions> _publicApiOptions;
        private readonly IPortalSessionStore _sessions;
        private readonly IPortalContentRepository _content;
        private readonly IPortalFavoritesRepository _favorites;
        private readonly IPortalDeviceSettingsRepository _deviceSettings;
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IMagEventRepository _events;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IPublicApiAccessResolver _accessResolver;
        private readonly IServerRepository _servers;
        private readonly IApiRequestFailureRecorder _recorder;
        private readonly IEpgChannelIdResolver _channelIds;
        private readonly TimeProvider _time;
        private readonly ILogger<PortalService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PortalService"/> class.
        /// </summary>
        public PortalService(
            IOptions<PortalOptions> options,
            IOptions<PublicApiOptions> publicApiOptions,
            IPortalSessionStore sessions,
            IPortalContentRepository content,
            IPortalFavoritesRepository favorites,
            IPortalDeviceSettingsRepository deviceSettings,
            ISubscriptionRepository subscriptions,
            IMagEventRepository events,
            IUnitOfWork unitOfWork,
            ISettingsSnapshotProvider settings,
            IPublicApiAccessResolver accessResolver,
            IServerRepository servers,
            IApiRequestFailureRecorder recorder,
            IEpgChannelIdResolver channelIds,
            TimeProvider time,
            ILogger<PortalService> logger)
        {
            _options = options;
            _publicApiOptions = publicApiOptions;
            _sessions = sessions;
            _content = content;
            _favorites = favorites;
            _deviceSettings = deviceSettings;
            _subscriptions = subscriptions;
            _events = events;
            _unitOfWork = unitOfWork;
            _settings = settings;
            _accessResolver = accessResolver;
            _servers = servers;
            _recorder = recorder;
            _channelIds = channelIds;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<PortalResponse> HandleAsync(
            PortalRequest request,
            CancellationToken cancellationToken = default)
        {
            var type = Normalize(request.Type);
            var action = Normalize(request.Action);
            var isProfileAction = type == "stb" && action == "get_profile";

            if (type == "stb" && action == "handshake")
            {
                return await HandleHandshakeAsync(request, cancellationToken);
            }

            var rawMac = request.Mac?.Trim();
            var canonicalMac = SubscriptionNormalizer.NormalizeMac(rawMac);

            if (canonicalMac is null)
            {
                await RecordFailureAsync(request, RouteMac(rawMac, null), ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            var token = request.Token?.Trim();

            if (string.IsNullOrEmpty(token) || !PortalTokens.IsWellFormedToken(token))
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            var tokenHash = PortalTokens.Hash(token);
            var ttl = TokenTtl();
            var stateAction = isProfileAction
                ? "get_profile"
                : "portal:" + (type ?? string.Empty) + ":" + (action ?? string.Empty);

            var used = await _sessions.UseAsync(
                canonicalMac,
                tokenHash,
                stateAction,
                cancellationToken);

            if (used.State is PortalSessionState.Unavailable)
            {
                _logger.LogWarning(
                    "The portal session store was unavailable while authenticating a portal request; " +
                    "failing closed.");
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            if (used.State is PortalSessionState.Annulled)
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            if (used.State is PortalSessionState.PendingForProfile && !isProfileAction)
            {
                await _sessions.DeleteIfCurrentAsync(canonicalMac, tokenHash, cancellationToken);
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            if (used.State is not (PortalSessionState.PendingForProfile or PortalSessionState.Profiled))
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            var pending = used.State is PortalSessionState.PendingForProfile;
            var row = await _subscriptions.GetPublicAccessAsync(null, canonicalMac, null, cancellationToken);

            if (row is null)
            {
                if (pending)
                {
                    await _sessions.DeleteIfCurrentAsync(canonicalMac, tokenHash, cancellationToken);
                }

                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            // A session is bound to the subscription that issued its handshake: deleting and
            // recreating a subscription with the same MAC (new identifier) must not let the old
            // token be reused against the new subscription.
            if (used.SubscriptionId is null || used.SubscriptionId != row.Id)
            {
                if (pending)
                {
                    await _sessions.DeleteIfCurrentAsync(canonicalMac, tokenHash, cancellationToken);
                }

                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            var effectiveStrict = row.HasPlan
                ? row.StrictStbDeviceId ?? false
                : row.IsStbLock;
            var presentedIdentity = PortalTokens.NormalizeDeviceIdentity(request.DeviceId, null);

            if (isProfileAction)
            {
                return await HandleGetProfileAsync(
                    request,
                    row,
                    canonicalMac,
                    tokenHash,
                    pending,
                    effectiveStrict,
                    presentedIdentity,
                    used.BoundDeviceHash,
                    ttl,
                    cancellationToken);
            }

            // Every non-profile action requires the then-effective strict STB lock to match the
            // session's bound device hash (and any identity the request still presents).
            var profilePolicy = await CheckPolicyAsync(request, canonicalMac, allowInactive: false, cancellationToken);

            if (!profilePolicy.Allowed)
            {
                var reason = profilePolicy.Reason ?? ApiRequestFailureReason.AuthFailed;
                await RecordFailureAsync(request, canonicalMac, reason, cancellationToken);

                return profilePolicy.IsInvalidIncomplete
                    ? AuthorizationFailed()
                    : AccessDenied();
            }

            if (effectiveStrict && !ProfiledStbMatches(row, used.BoundDeviceHash, presentedIdentity))
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AccessDenied();
            }

            if (!IsKnownAction(type, action))
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.UnknownId, cancellationToken);
                return NotFound();
            }

            var result = await DispatchAsync(
                request,
                row,
                canonicalMac,
                type ?? string.Empty,
                action ?? string.Empty,
                presentedIdentity,
                cancellationToken);

            // Profiled TTL slides only on a successful handled action; policy denials and unknown
            // actions above return before this point and never extend the session.
            if (result.Kind is PortalResponseKind.Json)
            {
                await _sessions.RefreshAsync(canonicalMac, tokenHash, ttl, cancellationToken);
            }

            return result;
        }

        private async Task<PortalResponse> HandleHandshakeAsync(
            PortalRequest request,
            CancellationToken cancellationToken)
        {
            var rawMac = request.Mac?.Trim();
            var canonicalMac = SubscriptionNormalizer.NormalizeMac(rawMac);
            var token = PortalTokens.GenerateToken();
            var random = PortalTokens.GenerateRandom();

            if (canonicalMac is not null)
            {
                var row = await _subscriptions.GetPublicAccessAsync(
                    playlistId: null,
                    canonicalMac,
                    playToken: null,
                    cancellationToken);

                if (row is not null)
                {
                    await _sessions.RotateAsync(
                        canonicalMac,
                        PortalTokens.Hash(token),
                        row.Id,
                        TokenTtl(),
                        cancellationToken);
                }
                else
                {
                    await RecordFailureAsync(
                        request,
                        canonicalMac,
                        ApiRequestFailureReason.AuthFailed,
                        cancellationToken);
                }
            }
            else
            {
                await RecordFailureAsync(
                    request,
                    RouteMac(rawMac, null),
                    ApiRequestFailureReason.AuthFailed,
                    cancellationToken);
            }

            return Json(new JsonObject
            {
                ["token"] = token,
                ["random"] = random,
                ["not_valid"] = 0
            });
        }

        private async Task<PortalResponse> HandleGetProfileAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            string tokenHash,
            bool pending,
            bool effectiveStrict,
            string? presentedIdentity,
            string? boundDeviceHash,
            TimeSpan ttl,
            CancellationToken cancellationToken)
        {
            var policy = await CheckPolicyAsync(request, canonicalMac, allowInactive: true, cancellationToken);

            if (!policy.Allowed)
            {
                if (pending)
                {
                    await _sessions.DeleteIfCurrentAsync(canonicalMac, tokenHash, cancellationToken);
                }

                var reason = policy.Reason ?? ApiRequestFailureReason.AuthFailed;
                await RecordFailureAsync(request, canonicalMac, reason, cancellationToken);

                return policy.IsInvalidIncomplete ? AuthorizationFailed() : AccessDenied();
            }

            string? deviceHash;

            if (pending)
            {
                if (effectiveStrict)
                {
                    var configured = row.StbDeviceId?.Trim();

                    if (string.IsNullOrEmpty(configured)
                        || presentedIdentity is null
                        || !string.Equals(presentedIdentity, configured, StringComparison.Ordinal))
                    {
                        await _sessions.DeleteIfCurrentAsync(canonicalMac, tokenHash, cancellationToken);
                        await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                        return AccessDenied();
                    }

                    deviceHash = PortalTokens.HashDeviceIdentity(presentedIdentity);
                }
                else
                {
                    // Non-strict skips every check and never writes the subscription; a presented
                    // identity is bound best-effort only so a later strict re-check has a value.
                    deviceHash = PortalTokens.HashDeviceIdentity(presentedIdentity);
                }

                var activated = await _sessions.ActivateProfileAsync(
                    canonicalMac,
                    tokenHash,
                    deviceHash,
                    ttl,
                    cancellationToken);

                if (activated.State is PortalSessionState.Activated or PortalSessionState.Profiled)
                {
                    // activated
                }
                else
                {
                    await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                    return AuthorizationFailed();
                }
            }
            else if (effectiveStrict
                && !ProfiledStbMatches(row, boundDeviceHash, presentedIdentity))
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AccessDenied();
            }

            var result = Json(await BuildProfileAsync(canonicalMac, row, cancellationToken));

            if (!pending)
            {
                await _sessions.RefreshAsync(canonicalMac, tokenHash, ttl, cancellationToken);
            }

            return result;
        }

        private async Task<PublicApiAccessOutcome> CheckPolicyAsync(
            PortalRequest request,
            string canonicalMac,
            bool allowInactive,
            CancellationToken cancellationToken)
            => await _accessResolver.ResolveAsync(
                new PublicApiGuardRequest
                {
                    AccessKind = PublicApiAccessKind.Mac,
                    MagMac = canonicalMac,
                    UserAgent = request.UserAgent,
                    RemoteAddress = request.RemoteAddress,
                    ForwardedFor = null,
                    AllowInactiveSubscription = allowInactive
                },
                request.ClientAddress,
                cancellationToken);

        private static bool ProfiledStbMatches(
            SubscriptionPublicAccessRow row,
            string? boundDeviceHash,
            string? presentedIdentity)
        {
            var configured = row.StbDeviceId?.Trim();

            if (string.IsNullOrEmpty(configured))
            {
                return false;
            }

            var configuredHash = PortalTokens.HashDeviceIdentity(configured);

            if (string.IsNullOrEmpty(boundDeviceHash)
                || !PortalTokens.HashEquals(boundDeviceHash, configuredHash))
            {
                return false;
            }

            if (presentedIdentity is not null
                && !string.Equals(presentedIdentity, configured, StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }

        private async Task<PortalResponse> DispatchAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            string type,
            string action,
            string? presentedIdentity,
            CancellationToken cancellationToken)
        {
            try
            {
                switch ((type, action))
                {
                    case ("stb", "get_modules"):
                        return Json(await BuildModulesAsync());
                    case ("stb", "get_main_info"):
                        return Json(await BuildMainInfoAsync(row, canonicalMac, cancellationToken));
                    case ("stb", "set_volume"):
                        return await HandleSetVolumeAsync(request, canonicalMac, cancellationToken);
                    case ("stb", "set_locale"):
                        return await HandleSetLocaleAsync(request, canonicalMac, cancellationToken);
                    case ("stb", "set_parent_password"):
                        return await HandleSetParentPasswordAsync(request, canonicalMac, cancellationToken);
                    case ("stb", "get_settings_profile"):
                        return Json(await BuildSettingsProfileAsync(canonicalMac, cancellationToken));
                    case ("stb", "get_localization"):
                    case ("stb", "get_tv_aspects"):
                        return Json(new JsonObject());
                    case ("stb", "get_storages"):
                    case ("stb", "get_preload_images"):
                        return Json(new JsonArray());
                    case ("stb", "check_portal_status"):
                        return Json(JsonValue.Create(0));
                    case ("remote_pvr", "get_active_recordings"):
                        return Json(new JsonArray());

                    case ("itv", "get_genres"):
                        return await HandleItvGenresAsync(row, cancellationToken);
                    case ("itv", "get_ordered_list"):
                        return await HandleItvOrderedListAsync(request, row, canonicalMac, cancellationToken);
                    case ("itv", "get_all_channels"):
                        return await HandleItvAllChannelsAsync(row, canonicalMac, cancellationToken);
                    case ("itv", "create_link"):
                        return await HandleCreateLinkAsync(request, row, canonicalMac, "itv", cancellationToken);
                    case ("itv", "get_short_epg"):
                        return await HandleItvShortEpgAsync(request, row, cancellationToken);
                    case ("itv", "get_epg_info"):
                        return await HandleItvEpgInfoAsync(request, row, cancellationToken);
                    case ("itv", "set_fav"):
                        return await HandleItvSetFavAsync(request, row, canonicalMac, cancellationToken);
                    case ("itv", "get_fav_ids"):
                        return await HandleItvGetFavIdsAsync(row, canonicalMac, cancellationToken);
                    case ("itv", "get_all_fav_channels"):
                        return await HandleItvAllFavChannelsAsync(row, canonicalMac, cancellationToken);

                    case ("vod", "get_categories"):
                        return await HandleCategoriesAsync(ContentType.VideoOnDemand, row, cancellationToken);
                    case ("vod", "get_ordered_list"):
                        return await HandleCatalogOrderedListAsync(request, row, canonicalMac, PortalFavoriteKind.Vod, cancellationToken);
                    case ("vod", "create_link"):
                        return await HandleCreateLinkAsync(request, row, canonicalMac, "vod", cancellationToken);
                    case ("vod", "get_abc"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Vod, "abc", cancellationToken);
                    case ("vod", "get_years"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Vod, "years", cancellationToken);
                    case ("vod", "get_genres_by_category_alias"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Vod, "genres", cancellationToken);
                    case ("vod", "set_fav"):
                        return await HandleCatalogFavAsync(request, row, canonicalMac, PortalFavoriteKind.Vod, add: true, cancellationToken);
                    case ("vod", "del_fav"):
                        return await HandleCatalogFavAsync(request, row, canonicalMac, PortalFavoriteKind.Vod, add: false, cancellationToken);

                    case ("series", "get_categories"):
                        return await HandleCategoriesAsync(ContentType.Series, row, cancellationToken);
                    case ("series", "get_ordered_list"):
                        return await HandleSeriesOrderedListAsync(request, row, canonicalMac, cancellationToken);
                    case ("series", "get_episodes"):
                        return await HandleSeriesEpisodesAsync(request, row, canonicalMac, cancellationToken);
                    case ("series", "create_link"):
                        return await HandleCreateLinkAsync(request, row, canonicalMac, "series", cancellationToken);
                    case ("series", "get_abc"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Series, "abc", cancellationToken);
                    case ("series", "get_years"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Series, "years", cancellationToken);
                    case ("series", "get_genres_by_category_alias"):
                        return await HandleSidebarOptionsAsync(row, canonicalMac, PortalFavoriteKind.Series, "genres", cancellationToken);
                    case ("series", "set_fav"):
                        return await HandleCatalogFavAsync(request, row, canonicalMac, PortalFavoriteKind.Series, add: true, cancellationToken);
                    case ("series", "del_fav"):
                        return await HandleCatalogFavAsync(request, row, canonicalMac, PortalFavoriteKind.Series, add: false, cancellationToken);

                    case ("watchdog", "get_events"):
                        return await HandleWatchdogGetEventsAsync(request, row, cancellationToken);
                    case ("watchdog", "confirm_event"):
                        return await HandleWatchdogConfirmEventAsync(request, row, cancellationToken);

                    default:
                        await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.UnknownId, cancellationToken);
                        return NotFound();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
        }

        // ---------------------------------------------------------------- stb actions

        private async Task<PortalResponse> HandleSetVolumeAsync(
            PortalRequest request,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var text = Query(request, "vol");

            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume)
                || volume < PortalLimits.VolumeMin
                || volume > PortalLimits.VolumeMax)
            {
                return Json(JsonValue.Create(false));
            }

            await _deviceSettings.UpsertAsync(
                canonicalMac,
                volume,
                locale: null,
                parentPassword: null,
                settingsProfileJson: null,
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Json(JsonValue.Create(true));
        }

        private async Task<PortalResponse> HandleSetLocaleAsync(
            PortalRequest request,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var locale = Query(request, "locale")?.Trim();

            if (string.IsNullOrEmpty(locale) || locale.Length > PortalLimits.LocaleMaxLength)
            {
                return Json(JsonValue.Create(false));
            }

            await _deviceSettings.UpsertAsync(
                canonicalMac,
                volume: null,
                locale,
                parentPassword: null,
                settingsProfileJson: null,
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Json(JsonValue.Create(true));
        }

        private async Task<PortalResponse> HandleSetParentPasswordAsync(
            PortalRequest request,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var pass = Query(request, "pass");
            var repeat = Query(request, "repeat_pass");

            if (string.IsNullOrWhiteSpace(pass)
                || string.IsNullOrWhiteSpace(repeat)
                || !string.Equals(pass, repeat, StringComparison.Ordinal)
                || pass.Length > PortalLimits.ParentPasswordMaxLength)
            {
                return Json(JsonValue.Create(false));
            }

            await _deviceSettings.UpsertAsync(
                canonicalMac,
                volume: null,
                locale: null,
                pass,
                settingsProfileJson: null,
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Json(JsonValue.Create(true));
        }

        // ---------------------------------------------------------------- profile builders

        private async Task<JsonObject> BuildProfileAsync(
            string canonicalMac,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var device = await _deviceSettings.GetByMacAsync(canonicalMac, cancellationToken);
            var mag = _settings.MagSnapshot;
            var status = SubscriptionStatusComposition.Compose(
                row.ExpireAt,
                row.OwnerBlocked,
                row.EffectiveTrial,
                _time.GetUtcNow());

            var isBlocked = status is SubscriptionStatus.Expired or SubscriptionStatus.Blocked;
            var blockMessage = status switch
            {
                SubscriptionStatus.Expired => "Subscription expired.",
                SubscriptionStatus.Blocked => "Account blocked.",
                _ => string.Empty
            };

            var theme = ThemeTemplate(mag.DefaultTheme);

            return new JsonObject
            {
                ["id"] = 1,
                ["name"] = "MAG Device",
                ["mac"] = canonicalMac,
                ["status"] = isBlocked ? 1 : 0,
                ["block_msg"] = blockMessage,
                ["hd"] = "1",
                ["locale"] = device?.Locale ?? PortalLimits.DefaultLocale,
                ["default_locale"] = PortalLimits.DefaultLocaleShort,
                ["stb_lang"] = PortalLimits.DefaultStbLanguage,
                ["default_timezone"] = _settings.ApplicationSnapshot.DefaultTimeZone,
                ["allowed_stb_types"] = LowerCaseArray(mag.AllowedStbTypes),
                ["allowed_recording_stb_types"] = LowerCaseArray(mag.AllowedRecordingStbTypes),
                ["strict_stb_type_check"] = mag.StrictSecurity ? 1 : 0,
                ["watchdog_timeout"] = 100,
                ["timeslot"] = 2,
                ["timeslot_ratio"] = 0.1,
                ["playback_limit"] = mag.PlaybackLimit,
                ["recording_max_length"] = mag.RecordingMaxLengthMinutes,
                ["max_local_recordings"] = mag.MaxLocalRecordings,
                ["show_channel_logos"] = mag.ShowChannelLogos ? 1 : 0,
                ["show_preview_logos"] = mag.ShowPreviewLogos ? 1 : 0,
                ["show_all_categories"] = mag.ShowAllCategories ? 1 : 0,
                ["strict_security"] = mag.StrictSecurity ? 1 : 0,
                ["theme"] = theme,
                ["default_container"] = MagContainerCatalog.NameOf(mag.DefaultContainer),
                ["storages"] = new JsonArray(),
                ["auth_access"] = 0,
                ["enable_settings"] = 0,
                ["enable_connection_problem_indication"] = 0,
                ["display_menu_after_loading"] = 0,
                ["force_ch_link_check"] = 0,
                ["fav_itv_on"] = 0,
                ["aspect"] = 16,
                ["audio_out"] = 0,
                ["screensaver_delay"] = 0,
                ["tv_playback_retry_limit"] = 3,
                ["update_url"] = string.Empty,
                ["image_version"] = string.Empty,
                ["parent_password"] = device?.ParentPassword ?? string.Empty,
                ["pri_audio_lang"] = string.Empty,
                ["sec_audio_lang"] = string.Empty,
                ["pri_subtitle_lang"] = string.Empty,
                ["sec_subtitle_lang"] = string.Empty,
                ["subtitle_size"] = 0,
                ["subtitle_color"] = 0,
                ["tv_channel_default_aspect"] = "fit",
                ["store_auth_data_on_stb"] = 0
            };
        }

        private Task<JsonObject> BuildModulesAsync()
        {
            var template = ThemeTemplate(_settings.MagSnapshot.DefaultTheme);
            var modules = new JsonArray("tv", "vclub", "sclub");

            return Task.FromResult(new JsonObject
            {
                ["all_modules"] = modules.DeepClone(),
                ["switchable_modules"] = modules.DeepClone(),
                ["disabled_modules"] = new JsonArray(),
                ["restricted_modules"] = new JsonArray(),
                ["template"] = template
            });
        }

        private async Task<JsonObject> BuildMainInfoAsync(
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var detail = await _subscriptions.GetAsync(row.Id, cancellationToken);
            var status = SubscriptionStatusComposition.Compose(
                row.ExpireAt,
                row.OwnerBlocked,
                row.EffectiveTrial,
                _time.GetUtcNow());
            var expiredOrBlocked = status is SubscriptionStatus.Expired or SubscriptionStatus.Blocked;

            return new JsonObject
            {
                ["id"] = 1,
                ["name"] = "MAG Device",
                ["mac"] = canonicalMac,
                ["status"] = expiredOrBlocked ? 1 : 0,
                ["phone"] = string.Empty,
                ["end_date"] = row.ExpireAt?.ToString("O", CultureInfo.InvariantCulture),
                ["tariff_plan"] = detail?.TariffPlanName
            };
        }

        private async Task<JsonObject> BuildSettingsProfileAsync(
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var device = await _deviceSettings.GetByMacAsync(canonicalMac, cancellationToken);
            var mag = _settings.MagSnapshot;

            return new JsonObject
            {
                ["volume"] = device?.Volume ?? 0,
                ["locale"] = device?.Locale ?? PortalLimits.DefaultLocale,
                ["parent_password"] = device?.ParentPassword ?? string.Empty,
                ["settings_profile"] = ParseSettingsProfile(device?.SettingsProfileJson),
                ["default_container"] = MagContainerCatalog.NameOf(mag.DefaultContainer),
                ["playback_limit"] = mag.PlaybackLimit
            };
        }

        private static JsonObject ParseSettingsProfile(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new JsonObject();
            }

            try
            {
                return JsonNode.Parse(json) as JsonObject ?? new JsonObject();
            }
            catch (JsonException)
            {
                return new JsonObject();
            }
        }

        // ---------------------------------------------------------------- ITV actions

        private async Task<PortalResponse> HandleItvGenresAsync(
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var categories = await VisibleItvCategoriesAsync(bouquets, channels, cancellationToken);

            return Json(CategoriesArray(categories));
        }

        private async Task<PortalResponse> HandleItvOrderedListAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var favorites = (await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Itv, cancellationToken)).ToHashSet();

            var genre = Query(request, "genre")?.Trim();
            Guid? genreId = null;

            if (!string.IsNullOrEmpty(genre) && genre != "*")
            {
                if (!Guid.TryParse(genre, out var parsed))
                {
                    return Json(BuildPage(new JsonArray(), 0, 1));
                }

                genreId = parsed;
            }

            IEnumerable<ChannelEntry> filtered = channels;

            if (genreId is { } wantedGenre)
            {
                filtered = filtered.Where(entry => entry.Row.CategoryId == wantedGenre);
            }

            if (Query(request, "fav") == "1")
            {
                filtered = filtered.Where(entry => favorites.Contains(entry.Row.Id));
            }

            var search = Query(request, "search")?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                filtered = filtered.Where(entry =>
                    entry.Row.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            var items = filtered.OrderBy(entry => entry.Number).ToList();
            var page = ParsePage(Query(request, "p"));
            var mag = _settings.MagSnapshot;
            var pageItems = items
                .Skip((page - 1) * PortalLimits.PageSize)
                .Take(PortalLimits.PageSize)
                .ToList();

            var data = new JsonArray();
            foreach (var entry in pageItems)
            {
                data.Add(ChannelItem(entry.Row, entry.Number, favorites.Contains(entry.Row.Id), mag));
            }

            return Json(BuildPage(data, items.Count, page));
        }

        private async Task<PortalResponse> HandleItvAllChannelsAsync(
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var favorites = (await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Itv, cancellationToken)).ToHashSet();
            var mag = _settings.MagSnapshot;
            var data = new JsonArray();

            foreach (var entry in channels)
            {
                data.Add(ChannelItem(entry.Row, entry.Number, favorites.Contains(entry.Row.Id), mag));
            }

            return Json(new JsonObject { ["data"] = data });
        }

        private async Task<PortalResponse> HandleItvSetFavAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var visibleIds = channels.Select(entry => entry.Row.Id).ToHashSet();
            var raw = Query(request, "fav_ch") ?? string.Empty;
            var wanted = new List<Guid>();

            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Guid.TryParse(part.Trim(), out var id) && visibleIds.Contains(id) && !wanted.Contains(id))
                {
                    wanted.Add(id);
                }
            }

            await _favorites.ReplaceKindAsync(canonicalMac, PortalFavoriteKind.Itv, wanted, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Json(JsonValue.Create(true));
        }

        private async Task<PortalResponse> HandleItvGetFavIdsAsync(
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var visibleIds = channels.Select(entry => entry.Row.Id).ToHashSet();
            var favorites = await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Itv, cancellationToken);

            var array = new JsonArray();
            foreach (var id in favorites.Where(visibleIds.Contains))
            {
                array.Add(id.ToString());
            }

            return Json(array);
        }

        private async Task<PortalResponse> HandleItvAllFavChannelsAsync(
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var favorites = (await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Itv, cancellationToken)).ToHashSet();
            var mag = _settings.MagSnapshot;
            var data = new JsonArray();

            foreach (var entry in channels.Where(entry => favorites.Contains(entry.Row.Id)))
            {
                data.Add(ChannelItem(entry.Row, entry.Number, true, mag));
            }

            return Json(new JsonObject { ["data"] = data });
        }

        private async Task<List<ChannelEntry>> LoadVisibleChannelsAsync(
            IReadOnlyCollection<Guid> bouquets,
            CancellationToken cancellationToken)
        {
            var rows = await _content.ListVisibleVideoStreamsAsync(bouquets, cancellationToken);
            var ordered = rows
                .OrderBy(row => row.CategoryName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Id)
                .ToList();

            var entries = new List<ChannelEntry>(ordered.Count);

            for (var index = 0; index < ordered.Count; index++)
            {
                entries.Add(new ChannelEntry(ordered[index], index + 1));
            }

            return entries;
        }

        private async Task<IReadOnlyList<PortalCategoryRow>> VisibleItvCategoriesAsync(
            IReadOnlyCollection<Guid> bouquets,
            IReadOnlyList<ChannelEntry> channels,
            CancellationToken cancellationToken)
        {
            var all = await _content.ListCategoriesAsync(ContentType.VideoStream, cancellationToken);

            if (_settings.MagSnapshot.ShowAllCategories)
            {
                return all;
            }

            var used = channels.Select(entry => entry.Row.CategoryId).ToHashSet();
            return all.Where(category => used.Contains(category.Id)).ToList();
        }

        private async Task<IReadOnlyList<PortalCategoryRow>> VisibleCatalogCategoriesAsync(
            ContentType type,
            IReadOnlyCollection<Guid> bouquetIds,
            CancellationToken cancellationToken)
        {
            var all = await _content.ListCategoriesAsync(type, cancellationToken);

            if (_settings.MagSnapshot.ShowAllCategories)
            {
                return all;
            }

            HashSet<Guid> used = type switch
            {
                ContentType.VideoOnDemand => (await _content.ListVisibleVodAsync(bouquetIds, cancellationToken))
                    .Select(item => item.CategoryId)
                    .ToHashSet(),
                ContentType.Series => (await _content.ListVisibleSeriesAsync(bouquetIds, cancellationToken))
                    .Select(item => item.CategoryId)
                    .ToHashSet(),
                _ => []
            };

            return all.Where(category => used.Contains(category.Id)).ToList();
        }

        private async Task<PortalResponse> HandleCategoriesAsync(
            ContentType type,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var categories = await VisibleCatalogCategoriesAsync(type, bouquets, cancellationToken);

            return Json(CategoriesArray(categories));
        }

        private static JsonArray CategoriesArray(IReadOnlyList<PortalCategoryRow> categories)
        {
            var array = new JsonArray();

            foreach (var category in categories)
            {
                var id = category.Id.ToString();
                array.Add(new JsonObject
                {
                    ["id"] = id,
                    ["title"] = category.Name,
                    ["alias"] = id
                });
            }

            return array;
        }

        private async Task<PortalResponse> HandleItvShortEpgAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var target = await LoadEpgTargetAsync(row, Query(request, "ch_id"), cancellationToken);

            if (target is null)
            {
                return Json(new JsonArray());
            }

            var programmes = await LoadProgrammesAsync(target, cancellationToken);
            var now = _time.GetUtcNow();
            var ordered = programmes.OrderBy(item => item.StartDate).ThenBy(item => item.Id).ToList();
            var currentIndex = ordered.FindLastIndex(item => item.StartDate <= now && item.EndDate > now);

            List<PortalProgrammeRow> selected;

            if (currentIndex >= 0)
            {
                var start = Math.Max(0, currentIndex - 1);
                var end = Math.Min(ordered.Count - 1, currentIndex + 2);
                selected = ordered.GetRange(start, end - start + 1);
            }
            else
            {
                selected = ordered.Where(item => item.StartDate >= now).Take(2).ToList();
            }

            return Json(EpgArray(selected, target.Stream.Id, target.Stream.ArchiveDays));
        }

        private async Task<PortalResponse> HandleItvEpgInfoAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var target = await LoadEpgTargetAsync(row, Query(request, "ch_id"), cancellationToken);

            if (target is null)
            {
                return Json(new JsonArray());
            }

            var programmes = await LoadProgrammesAsync(target, cancellationToken);
            var now = _time.GetUtcNow();
            var period = ParsePeriod(Query(request, "period"));
            var until = now.AddDays(period);
            var selected = programmes
                .Where(item => item.EndDate > now && item.StartDate <= until)
                .OrderBy(item => item.StartDate)
                .ThenBy(item => item.Id)
                .ToList();

            return Json(EpgArray(selected, target.Stream.Id, target.Stream.ArchiveDays));
        }

        private async Task<EpgTarget?> LoadEpgTargetAsync(
            SubscriptionPublicAccessRow row,
            string? streamIdText,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(streamIdText, out var streamId))
            {
                return null;
            }

            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var stream = await _content.GetVisibleVideoStreamAsync(streamId, bouquets, cancellationToken);

            if (stream is null || stream.EpgSourceId is null || string.IsNullOrWhiteSpace(stream.EpgChannelKey))
            {
                return null;
            }

            return new EpgTarget(stream, stream.EpgSourceId.Value, stream.EpgChannelKey);
        }

        private async Task<List<PortalProgrammeRow>> LoadProgrammesAsync(
            EpgTarget target,
            CancellationToken cancellationToken)
        {
            // Resolve the shared XMLTV channel id so the portal's guide identity follows the same
            // channel-id parity as the public XMLTV endpoint; the Stalker wire contract keeps the
            // programme list keyed by the channel's stream id.
            _ = _channelIds.Resolve(target.SourceId, target.ChannelKey);

            return (await _content.ListProgrammesAsync(target.SourceId, target.ChannelKey, cancellationToken))
                .ToList();
        }

        private JsonArray EpgArray(
            IReadOnlyList<PortalProgrammeRow> programmes,
            Guid streamId,
            int archiveDays)
        {
            var zone = ResolveTimeZone(_settings.ApplicationSnapshot.DefaultTimeZone);
            var array = new JsonArray();

            foreach (var programme in programmes)
            {
                var startLocal = TimeZoneInfo.ConvertTime(programme.StartDate, zone);
                var stopLocal = TimeZoneInfo.ConvertTime(programme.EndDate, zone);

                array.Add(new JsonObject
                {
                    ["id"] = programme.Id.ToString(),
                    ["ch_id"] = streamId.ToString(),
                    ["name"] = programme.Title,
                    ["descr"] = programme.Description ?? string.Empty,
                    ["t_time"] = startLocal.ToString("HH:mm", CultureInfo.InvariantCulture),
                    ["t_time_to"] = stopLocal.ToString("HH:mm", CultureInfo.InvariantCulture),
                    ["start_timestamp"] = programme.StartDate.ToUnixTimeSeconds(),
                    ["stop_timestamp"] = programme.EndDate.ToUnixTimeSeconds(),
                    ["duration"] = (long)(programme.EndDate - programme.StartDate).TotalSeconds,
                    ["on_date"] = startLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["mark_archive"] = archiveDays > 0 ? 1 : 0,
                    ["mark_rec"] = 0
                });
            }

            return array;
        }

        // ---------------------------------------------------------------- VOD / series

        private async Task<PortalResponse> HandleCatalogOrderedListAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            PortalFavoriteKind kind,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);

            if (kind is PortalFavoriteKind.Vod)
            {
                var items = await _content.ListVisibleVodAsync(bouquets, cancellationToken);
                var favorites = (await _favorites.ListIdsAsync(canonicalMac, kind, cancellationToken)).ToHashSet();
                var filtered = FilterCatalogItems(
                    request,
                    items.Select(item => new CatalogEntry(
                        item.Id,
                        item.Name,
                        item.CategoryId,
                        item.Genres,
                        item.ReleaseDate,
                        item.Rating,
                        item.CreatedAt)).ToList(),
                    favorites);
                var page = ParsePage(Query(request, "p"));
                var mag = _settings.MagSnapshot;
                var ordered = SortCatalog(filtered, Query(request, "sortby"));
                var pageItems = ordered
                    .Skip((page - 1) * PortalLimits.PageSize)
                    .Take(PortalLimits.PageSize)
                    .Select(entry => items.First(item => item.Id == entry.Id))
                    .ToList();
                var data = new JsonArray();
                var favoriteLookup = filtered.Select(entry => entry.Id).ToHashSet();

                foreach (var item in pageItems)
                {
                    data.Add(VodItem(item, favorites.Contains(item.Id), mag));
                }

                return Json(BuildPage(data, filtered.Count, page));
            }
            else
            {
                var items = await _content.ListVisibleSeriesAsync(bouquets, cancellationToken);
                var favorites = (await _favorites.ListIdsAsync(canonicalMac, kind, cancellationToken)).ToHashSet();
                var filtered = FilterCatalogItems(
                    request,
                    items.Select(item => new CatalogEntry(
                        item.Id,
                        item.Name,
                        item.CategoryId,
                        item.Genres,
                        item.ReleaseDate,
                        item.Rating,
                        item.CreatedAt)).ToList(),
                    favorites);
                var page = ParsePage(Query(request, "p"));
                var mag = _settings.MagSnapshot;
                var ordered = SortCatalog(filtered, Query(request, "sortby"));
                var pageItems = ordered
                    .Skip((page - 1) * PortalLimits.PageSize)
                    .Take(PortalLimits.PageSize)
                    .Select(entry => items.First(item => item.Id == entry.Id))
                    .ToList();
                var data = new JsonArray();

                foreach (var item in pageItems)
                {
                    data.Add(SeriesItem(item, favorites.Contains(item.Id), mag));
                }

                return Json(BuildPage(data, filtered.Count, page));
            }
        }

        private List<CatalogEntry> FilterCatalogItems(
            PortalRequest request,
            List<CatalogEntry> items,
            HashSet<Guid> favorites)
        {
            var categoryText = (Query(request, "category") ?? Query(request, "category_alias"))?.Trim();

            if (!string.IsNullOrEmpty(categoryText) && categoryText != "*")
            {
                if (!Guid.TryParse(categoryText, out var categoryId))
                {
                    return [];
                }

                items = items.Where(item => item.CategoryId == categoryId).ToList();
            }

            var abc = Query(request, "abc")?.Trim();
            if (!string.IsNullOrEmpty(abc))
            {
                items = items
                    .Where(item =>
                        item.Name.Length > 0
                        && string.Equals(item.Name[..1], abc[..1], StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            var genre = Query(request, "genre")?.Trim();
            if (!string.IsNullOrEmpty(genre) && genre != "*")
            {
                items = items
                    .Where(item => item.Genres.Any(value =>
                        string.Equals(value, genre, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            var years = Query(request, "years")?.Trim();
            if (!string.IsNullOrEmpty(years))
            {
                if (!int.TryParse(years, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
                {
                    return [];
                }

                items = items.Where(item => item.ReleaseDate?.Year == year).ToList();
            }

            if (Query(request, "fav") == "1")
            {
                items = items.Where(item => favorites.Contains(item.Id)).ToList();
            }

            var search = Query(request, "search")?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                items = items.Where(item =>
                    item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return items;
        }

        private static List<CatalogEntry> SortCatalog(List<CatalogEntry> items, string? sortby)
        {
            var sort = sortby?.Trim().ToLowerInvariant() ?? "added";

            IEnumerable<CatalogEntry> ordered = sort switch
            {
                "name" => items
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Id),
                "rating" => items
                    .OrderByDescending(item => item.Rating.HasValue)
                    .ThenByDescending(item => item.Rating)
                    .ThenBy(item => item.Id),
                "year" => items
                    .OrderByDescending(item => item.ReleaseDate.HasValue)
                    .ThenByDescending(item => item.ReleaseDate)
                    .ThenBy(item => item.Id),
                _ => items
                    .OrderByDescending(item => item.CreatedAt)
                    .ThenBy(item => item.Id)
            };

            return ordered.ToList();
        }

        private async Task<PortalResponse> HandleSeriesOrderedListAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var movieId = Query(request, "movie_id")?.Trim();

            if (!string.IsNullOrEmpty(movieId))
            {
                if (!Guid.TryParse(movieId, out var seriesId))
                {
                    return Json(BuildPage(new JsonArray(), 0, ParsePage(Query(request, "p"))));
                }

                return await SeriesEpisodesPageAsync(
                    request,
                    row,
                    canonicalMac,
                    seriesId,
                    cancellationToken);
            }

            return await HandleCatalogOrderedListAsync(
                request,
                row,
                canonicalMac,
                PortalFavoriteKind.Series,
                cancellationToken);
        }

        private async Task<PortalResponse> HandleSeriesEpisodesAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            CancellationToken cancellationToken)
        {
            var seriesText = Query(request, "series_id") ?? Query(request, "movie_id");

            if (!Guid.TryParse(seriesText?.Trim(), out var seriesId))
            {
                return Json(new JsonArray());
            }

            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var series = await _content.GetVisibleSeriesAsync(seriesId, bouquets, cancellationToken);

            if (series is null)
            {
                return Json(new JsonArray());
            }

            var episodes = await LoadEpisodesAsync(bouquets, seriesId, Query(request, "season_id"), cancellationToken);
            var favorites = (await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Series, cancellationToken)).ToHashSet();
            var mag = _settings.MagSnapshot;
            var array = new JsonArray();

            foreach (var episode in episodes)
            {
                array.Add(EpisodeItem(episode, favorites.Contains(seriesId), mag));
            }

            return Json(array);
        }

        private async Task<PortalResponse> SeriesEpisodesPageAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            Guid seriesId,
            CancellationToken cancellationToken)
        {
            var page = ParsePage(Query(request, "p"));
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var series = await _content.GetVisibleSeriesAsync(seriesId, bouquets, cancellationToken);

            if (series is null)
            {
                return Json(BuildPage(new JsonArray(), 0, page));
            }

            var episodes = await LoadEpisodesAsync(bouquets, seriesId, Query(request, "season_id"), cancellationToken);
            var favorites = (await _favorites.ListIdsAsync(canonicalMac, PortalFavoriteKind.Series, cancellationToken)).ToHashSet();
            var mag = _settings.MagSnapshot;
            var pageItems = episodes
                .Skip((page - 1) * PortalLimits.PageSize)
                .Take(PortalLimits.PageSize)
                .ToList();
            var data = new JsonArray();

            foreach (var episode in pageItems)
            {
                data.Add(EpisodeItem(episode, favorites.Contains(seriesId), mag));
            }

            return Json(BuildPage(data, episodes.Count, page));
        }

        private async Task<List<PortalEpisodeRow>> LoadEpisodesAsync(
            IReadOnlyCollection<Guid> bouquets,
            Guid seriesId,
            string? seasonText,
            CancellationToken cancellationToken)
        {
            var episodes = (await _content.ListVisibleEpisodesAsync(seriesId, bouquets, cancellationToken)).ToList();

            if (!string.IsNullOrWhiteSpace(seasonText))
            {
                if (!int.TryParse(seasonText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var season))
                {
                    return [];
                }

                episodes = episodes.Where(episode => episode.SeasonNumber == season).ToList();
            }

            return episodes
                .OrderBy(episode => episode.SeasonNumber)
                .ThenBy(episode => episode.EpisodeNumber)
                .ThenBy(episode => episode.Id)
                .ToList();
        }

        private async Task<PortalResponse> HandleSidebarOptionsAsync(
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            PortalFavoriteKind kind,
            string mode,
            CancellationToken cancellationToken)
        {
            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var array = new JsonArray();

            if (kind is PortalFavoriteKind.Vod)
            {
                var items = await _content.ListVisibleVodAsync(bouquets, cancellationToken);
                var entries = items
                    .Select(item => new CatalogEntry(
                        item.Id,
                        item.Name,
                        item.CategoryId,
                        item.Genres,
                        item.ReleaseDate,
                        item.Rating,
                        item.CreatedAt))
                    .ToList();

                AddSidebarOptions(array, entries, mode);
            }
            else
            {
                var items = await _content.ListVisibleSeriesAsync(bouquets, cancellationToken);
                var entries = items
                    .Select(item => new CatalogEntry(
                        item.Id,
                        item.Name,
                        item.CategoryId,
                        item.Genres,
                        item.ReleaseDate,
                        item.Rating,
                        item.CreatedAt))
                    .ToList();

                AddSidebarOptions(array, entries, mode);
            }

            return Json(array);
        }

        private static void AddSidebarOptions(JsonArray array, List<CatalogEntry> entries, string mode)
        {
            if (mode == "abc")
            {
                var letters = entries
                    .Where(item => item.Name.Length > 0)
                    .Select(item => item.Name[..1].ToUpperInvariant())
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(letter => letter, StringComparer.Ordinal);

                foreach (var letter in letters)
                {
                    array.Add(new JsonObject { ["id"] = letter, ["title"] = letter });
                }
            }
            else if (mode == "years")
            {
                var years = entries
                    .Where(item => item.ReleaseDate.HasValue)
                    .Select(item => item.ReleaseDate!.Value.Year)
                    .Distinct()
                    .OrderByDescending(year => year);

                foreach (var year in years)
                {
                    var text = year.ToString(CultureInfo.InvariantCulture);
                    array.Add(new JsonObject { ["id"] = text, ["title"] = text });
                }
            }
            else
            {
                var genres = entries
                    .SelectMany(item => item.Genres)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase);

                foreach (var genre in genres)
                {
                    array.Add(new JsonObject { ["id"] = genre, ["title"] = genre });
                }
            }
        }

        private async Task<PortalResponse> HandleCatalogFavAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            PortalFavoriteKind kind,
            bool add,
            CancellationToken cancellationToken)
        {
            var idText = Query(request, "video_id")?.Trim();

            if (!Guid.TryParse(idText, out var contentId))
            {
                return Json(JsonValue.Create(true));
            }

            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var exists = kind is PortalFavoriteKind.Vod
                ? await _content.GetVisibleVodAsync(contentId, bouquets, cancellationToken) is not null
                : await _content.GetVisibleSeriesAsync(contentId, bouquets, cancellationToken) is not null;

            if (exists)
            {
                if (add)
                {
                    await _favorites.AddAsync(canonicalMac, kind, contentId, cancellationToken);
                }
                else
                {
                    await _favorites.RemoveAsync(canonicalMac, kind, contentId, cancellationToken);
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return Json(JsonValue.Create(true));
        }

        // ---------------------------------------------------------------- create_link

        private async Task<PortalResponse> HandleCreateLinkAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            string canonicalMac,
            string type,
            CancellationToken cancellationToken)
        {
            var nothing = Json(NothingToPlay());
            var cmd = Query(request, "cmd");

            if (!PortalCmd.TryParseTarget(cmd, type, out var targetId))
            {
                return nothing;
            }

            var mainServer = await _servers.GetAsync(MainServer.Id, cancellationToken);

            // The allowed-host check uses the same trusted-proxy-aware authority the generated URL
            // is built from, so behind a trusted proxy X-Forwarded-Host is honoured consistently.
            if (!PortalCmd.IsAllowedHostForRequest(
                cmd,
                request.RemoteAddress,
                request.Host,
                request.Scheme,
                request.ForwardedHost,
                request.ForwardedProto,
                _publicApiOptions.Value.TrustedProxies,
                mainServer))
            {
                return nothing;
            }

            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var visible = type switch
            {
                "itv" => await _content.GetVisibleVideoStreamAsync(targetId, bouquets, cancellationToken) is not null,
                "vod" => await _content.GetVisibleVodAsync(targetId, bouquets, cancellationToken) is not null,
                "series" => await _content.GetVisibleEpisodeAsync(targetId, bouquets, cancellationToken) is not null,
                _ => false
            };

            if (!visible)
            {
                return nothing;
            }

            var token = PortalTokens.GenerateToken();
            var updated = await _subscriptions.SetPlayTokenAsync(
                row.Id,
                token,
                _time.GetUtcNow(),
                cancellationToken);

            if (!updated)
            {
                await RecordFailureAsync(request, canonicalMac, ApiRequestFailureReason.AuthFailed, cancellationToken);
                return AuthorizationFailed();
            }

            var authority = PublicApiRequestAuthority.Resolve(
                request.RemoteAddress,
                request.Host,
                request.Scheme,
                request.ForwardedHost,
                request.ForwardedProto,
                _publicApiOptions.Value.TrustedProxies);

            var path = type switch
            {
                "itv" => $"/live/{canonicalMac}/{targetId:D}",
                "vod" => $"/vod/{canonicalMac}/{targetId:D}",
                _ => $"/series/{canonicalMac}/{targetId:D}"
            };

            var url = $"{authority}{path}?play_token={token}";

            return Json(new JsonObject
            {
                ["cmd"] = url,
                ["storage_id"] = 0
            });
        }

        private static JsonObject NothingToPlay()
            => new()
            {
                ["error"] = PortalLimits.NothingToPlay
            };

        // ---------------------------------------------------------------- watchdog

        private async Task<PortalResponse> HandleWatchdogGetEventsAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var activeText = Query(request, "event_active_id")?.Trim();
            Guid? exceptId = Guid.TryParse(activeText, out var parsedActive) ? parsedActive : null;

            for (var attempt = 0; attempt < 64; attempt++)
            {
                var magEvent = await _events.GetNextUnconfirmedAsync(row.Id, exceptId, cancellationToken);

                if (magEvent is null)
                {
                    return Json(new JsonObject
                    {
                        ["data"] = new JsonObject { ["msgs"] = 0 }
                    });
                }

                String? wireEvent;
                string message;
                var needConfirm = 0;
                var playChannelNumber = -1;

                switch (magEvent.EventType)
                {
                    case MagEventType.SendMessage:
                        wireEvent = "send_msg";
                        message = magEvent.Message ?? string.Empty;
                        needConfirm = 1;
                        break;

                    case MagEventType.PlayChannel:
                        wireEvent = "play_channel";
                        message = string.Empty;
                        playChannelNumber = await ResolvePlayChannelNumberAsync(row, magEvent, cancellationToken);

                        if (playChannelNumber <= 0)
                        {
                            await _events.ConfirmAsync(row.Id, magEvent.Id, cancellationToken);
                            continue;
                        }

                        message = playChannelNumber.ToString(CultureInfo.InvariantCulture);
                        break;

                    case MagEventType.ReloadPortal:
                        wireEvent = "reload_portal";
                        message = string.Empty;
                        break;

                    case MagEventType.RebootDevice:
                        wireEvent = "reboot";
                        message = string.Empty;
                        break;

                    case MagEventType.ClosePortal:
                        wireEvent = "cut_off";
                        message = string.Empty;
                        break;

                    case MagEventType.ResetStbLock:
                        wireEvent = "cut_on";
                        message = string.Empty;
                        break;

                    default:
                        await _events.ConfirmAsync(row.Id, magEvent.Id, cancellationToken);
                        continue;
                }

                // Design D5: only send_msg requires confirmation. Every other wire event answers
                // need_confirm:0 and is atomically marked Confirmed as delivered (single-use),
                // regardless of the stored NeedConfirm flag.
                if (magEvent.EventType is not MagEventType.SendMessage)
                {
                    needConfirm = 0;
                    await _events.ConfirmAsync(row.Id, magEvent.Id, cancellationToken);
                }

                return Json(new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["msgs"] = 1,
                        ["id"] = magEvent.Id.ToString(),
                        ["event"] = wireEvent,
                        ["msg"] = message,
                        ["need_confirm"] = needConfirm,
                        ["auto_hide_timeout"] = magEvent.AutoHideTimeout ? 1 : 0,
                        ["reboot_after_ok"] = magEvent.RebootAfterOk ? 1 : 0,
                        ["additional_services_on"] = magEvent.AdditionalServicesOn ? 1 : 0,
                        ["anec"] = magEvent.Anec ? 1 : 0,
                        ["vclub"] = magEvent.Vclub ? 1 : 0,
                        ["send_time"] = magEvent.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                    }
                });
            }

            return Json(new JsonObject { ["data"] = new JsonObject { ["msgs"] = 0 } });
        }

        private async Task<int> ResolvePlayChannelNumberAsync(
            SubscriptionPublicAccessRow row,
            MagEvent magEvent,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(magEvent.Message?.Trim(), out var streamId))
            {
                return 0;
            }

            var bouquets = await BouquetIdsAsync(row.Id, cancellationToken);
            var channels = await LoadVisibleChannelsAsync(bouquets, cancellationToken);
            var match = channels.FirstOrDefault(entry => entry.Row.Id == streamId);

            return match?.Number ?? 0;
        }

        private async Task<PortalResponse> HandleWatchdogConfirmEventAsync(
            PortalRequest request,
            SubscriptionPublicAccessRow row,
            CancellationToken cancellationToken)
        {
            var text = Query(request, "event_active_id")?.Trim();

            if (Guid.TryParse(text, out var eventId))
            {
                await _events.ConfirmAsync(row.Id, eventId, cancellationToken);
            }

            return Json(JsonValue.Create(true));
        }

        // ---------------------------------------------------------------- wire item builders

        private JsonObject ChannelItem(
            PortalVideoStreamRow row,
            int number,
            bool favorite,
            MagSettingsSnapshot mag)
            => new()
            {
                ["id"] = row.Id.ToString(),
                ["name"] = row.Name,
                ["number"] = number,
                ["cmd"] = $"http://localhost/ch/{row.Id:D}",
                ["logo"] = mag.ShowChannelLogos ? row.LogoUrl ?? string.Empty : string.Empty,
                ["tv_genre_id"] = row.CategoryId.ToString(),
                ["archive"] = row.ArchiveDays > 0 ? 1 : 0,
                ["tv_archive_duration"] = row.ArchiveDays,
                ["hd"] = 1,
                ["censored"] = 0,
                ["locked"] = 0,
                ["fav"] = favorite ? 1 : 0,
                ["cur_playing"] = string.Empty
            };

        private static JsonObject VodItem(PortalVodRow item, bool favorite, MagSettingsSnapshot mag)
        {
            var rating = item.Rating ?? 0m;
            var preview = mag.ShowPreviewLogos;

            return new JsonObject
            {
                ["id"] = item.Id.ToString(),
                ["name"] = item.Name,
                ["cmd"] = $"http://localhost/vod/{item.Id:D}",
                ["year"] = item.ReleaseDate?.Year ?? 0,
                ["genres_str"] = string.Join(", ", item.Genres),
                ["rating"] = rating,
                ["rating_imdb"] = rating,
                ["time"] = string.Empty,
                ["description"] = item.Plot ?? string.Empty,
                ["screenshot_uri"] = preview ? item.BackdropUrl ?? string.Empty : string.Empty,
                ["cover"] = preview ? item.PosterUrl ?? string.Empty : string.Empty,
                ["fav"] = favorite ? 1 : 0,
                ["is_movie"] = 1,
                ["hd"] = 1,
                ["sd"] = 1,
                ["added"] = item.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }

        private static JsonObject SeriesItem(PortalSeriesRow item, bool favorite, MagSettingsSnapshot mag)
        {
            var rating = item.Rating ?? 0m;
            var preview = mag.ShowPreviewLogos;

            return new JsonObject
            {
                ["id"] = item.Id.ToString(),
                ["name"] = item.Name,
                ["cmd"] = $"http://localhost/series/{item.Id:D}",
                ["year"] = item.ReleaseDate?.Year ?? 0,
                ["genres_str"] = string.Join(", ", item.Genres),
                ["rating"] = rating,
                ["description"] = item.Plot ?? string.Empty,
                ["screenshot_uri"] = preview ? item.BackdropUrl ?? string.Empty : string.Empty,
                ["cover"] = preview ? item.PosterUrl ?? string.Empty : string.Empty,
                ["fav"] = favorite ? 1 : 0,
                ["is_movie"] = 1,
                ["hd"] = 1,
                ["sd"] = 1,
                ["added"] = item.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }

        private static JsonObject EpisodeItem(PortalEpisodeRow episode, bool favorite, MagSettingsSnapshot mag)
        {
            var preview = mag.ShowPreviewLogos;
            var image = preview ? episode.ImageUrl ?? string.Empty : string.Empty;

            return new JsonObject
            {
                ["id"] = episode.Id.ToString(),
                ["name"] = episode.Name ?? string.Empty,
                ["cmd"] = $"http://localhost/episode/{episode.Id:D}",
                ["series"] = episode.SeriesId.ToString(),
                ["season_number"] = episode.SeasonNumber,
                ["episode_number"] = episode.EpisodeNumber,
                ["description"] = episode.Plot ?? string.Empty,
                ["rating"] = episode.Rating ?? 0m,
                ["year"] = episode.ReleaseDate?.Year ?? 0,
                ["cover"] = image,
                ["screenshot_uri"] = image,
                ["fav"] = favorite ? 1 : 0,
                ["is_file"] = 1,
                ["has_files"] = 1
            };
        }

        private static JsonObject BuildPage(JsonArray data, int totalItems, int page)
            => new()
            {
                ["data"] = data,
                ["total_items"] = totalItems,
                ["cur_page"] = page,
                ["selected_item"] = 0
            };

        // ---------------------------------------------------------------- helpers

        private async Task<IReadOnlyList<Guid>> BouquetIdsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken)
            => await _content.GetEffectiveBouquetIdsAsync(subscriptionId, cancellationToken);

        private TimeSpan TokenTtl() => _options.Value.TokenTtl;

        private static bool IsKnownAction(string? type, string? action)
            => (type, action) switch
            {
                ("stb", "get_modules")
                    or ("stb", "get_main_info")
                    or ("stb", "set_volume")
                    or ("stb", "set_locale")
                    or ("stb", "set_parent_password")
                    or ("stb", "get_settings_profile")
                    or ("stb", "get_localization")
                    or ("stb", "get_tv_aspects")
                    or ("stb", "get_storages")
                    or ("stb", "get_preload_images")
                    or ("stb", "check_portal_status")
                    or ("remote_pvr", "get_active_recordings")
                    or ("itv", "get_genres")
                    or ("itv", "get_ordered_list")
                    or ("itv", "get_all_channels")
                    or ("itv", "create_link")
                    or ("itv", "get_short_epg")
                    or ("itv", "get_epg_info")
                    or ("itv", "set_fav")
                    or ("itv", "get_fav_ids")
                    or ("itv", "get_all_fav_channels")
                    or ("vod", "get_categories")
                    or ("vod", "get_ordered_list")
                    or ("vod", "create_link")
                    or ("vod", "get_abc")
                    or ("vod", "get_years")
                    or ("vod", "get_genres_by_category_alias")
                    or ("vod", "set_fav")
                    or ("vod", "del_fav")
                    or ("series", "get_categories")
                    or ("series", "get_ordered_list")
                    or ("series", "get_episodes")
                    or ("series", "create_link")
                    or ("series", "get_abc")
                    or ("series", "get_years")
                    or ("series", "get_genres_by_category_alias")
                    or ("series", "set_fav")
                    or ("series", "del_fav")
                    or ("watchdog", "get_events")
                    or ("watchdog", "confirm_event")
                    => true,
                _ => false
            };

        private async Task RecordFailureAsync(
            PortalRequest request,
            string routeMac,
            ApiRequestFailureReason reason,
            CancellationToken cancellationToken)
            => await _recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = request.ClientAddress,
                    SubscriptionData = routeMac,
                    Reason = reason,
                    Description = PublicApiDescriptions.Describe(reason)
                },
                cancellationToken);

        private static string RouteMac(string? rawMac, string? canonicalMac)
            => canonicalMac ?? (string.IsNullOrWhiteSpace(rawMac) ? "unknown" : rawMac.Trim());

        private static string? Normalize(string? value)
        {
            var trimmed = value?.Trim();

            return string.IsNullOrEmpty(trimmed) ? null : trimmed.ToLowerInvariant();
        }

        private static string? Query(PortalRequest request, string name)
        {
            if (request.Query.TryGetValue(name, out var exact))
            {
                return exact;
            }

            foreach (var pair in request.Query)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }

            return null;
        }

        private static int ParsePage(string? value)
            => int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var page)
                && page > 0
                    ? page
                    : 1;

        private static int ParsePeriod(string? value)
        {
            if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var period))
            {
                return 3;
            }

            return Math.Clamp(period, 1, 7);
        }

        private static string ThemeTemplate(MagTheme theme) => theme switch
        {
            MagTheme.Default => "default",
            MagTheme.Digital => "digital",
            MagTheme.Emerald => "emerald",
            MagTheme.Cappucino => "cappuccino",
            MagTheme.OceanBlue => "ocean_blue",
            _ => "default"
        };

        private static JsonArray LowerCaseArray(IEnumerable<string> values)
        {
            var array = new JsonArray();

            foreach (var value in values)
            {
                array.Add(value.Trim().ToLowerInvariant());
            }

            return array;
        }

        private static TimeZoneInfo ResolveTimeZone(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return TimeZoneInfo.Utc;
            }

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
            catch (InvalidTimeZoneException)
            {
                return TimeZoneInfo.Utc;
            }
        }

        private static string Envelope(JsonNode? js)
            => JsonSerializer.Serialize(new JsonObject { ["js"] = js }, JsonOptions);

        private static PortalResponse Json(JsonNode? js)
            => new() { Kind = PortalResponseKind.Json, Json = Envelope(js) };

        private static PortalResponse AuthorizationFailed()
            => new() { Kind = PortalResponseKind.AuthorizationFailed };

        private static PortalResponse AccessDenied()
            => new() { Kind = PortalResponseKind.AccessDenied };

        private static PortalResponse NotFound()
            => new() { Kind = PortalResponseKind.NotFound };

        private sealed record ChannelEntry(PortalVideoStreamRow Row, int Number);

        private sealed record CatalogEntry(
            Guid Id,
            string Name,
            Guid CategoryId,
            IReadOnlyList<string> Genres,
            DateOnly? ReleaseDate,
            decimal? Rating,
            DateTimeOffset CreatedAt);

        private sealed record EpgTarget(
            PortalVideoStreamRow Stream,
            Guid SourceId,
            string ChannelKey);
    }
}
