> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## The public Player API: `/player_api/{playlist-id}`

The read-only public surface external player applications consume: subscription/server base info, subscription-scoped catalogues and programme guide. It reuses the P0 public-API guard (`PublicApiGuardMiddleware`), the shared `IEpgChannelIdResolver` and the fail-open Redis cache pattern (`RedisEpgGuideCache`). There is **no write endpoint, CSRF check, authenticated permission surface, new dependency or frontend UI**; the only schema change is the nullable `series.country_code` column added by `AddSeriesCountryCode`.

### Access, neutral 404 and the base-info exception

Every action declares its own `[PublicApiEndpoint(PublicApiAccessKind.PlaylistId, "player_api_not_found", "There is no player API data for this request.")]`. The shared guard runs after authentication/authorization and before MVC, so it runs before any controller or Redis cache read. Every refusal — unknown/malformed playlist id, blacklisted request, missing required user agent, throttled request, expired/blocked subscription and subscription flag denial (IP/UA allowlist, hidden pins, etc.) — is the neutral `404` JSON envelope `{"code":"player_api_not_found","message":"There is no player API data for this request."}` with `Cache-Control: no-store` and a failure row in `api_request_failures` (recorded through `IApiRequestFailureRecorder`).

- **Base-info exception (`GET /player_api/{playlist-id}` only).** The base-info action passes `allowInactiveSubscription: true` to `PublicApiEndpointAttribute`. The resolver skips only the `Expired`/`Blocked` status denial: blacklist, `RequireUserAgent`, throttle, `IpWhitelist`, `UserAgentWhitelist`, existing country/ISP pins and effective flag logic still apply, and a flag denial on base info is still the neutral `404`. No new country/ISP pin is written for an inactive subscription (`allowNewPin` is true only for `Active`/`Trial`); existing pins still compare and an effective-off flag still clears its stale pin. `IsStbLock` stays recorded only until P4.
- **Unknown playlist ids stay `404`** on every endpoint including base info. The base-info response reports `subscription.status` as `expired` or `blocked` when the known subscription is inactive.
- **GET only.** No write route exists. Other methods on a `/player_api/...` path reach the shared status-page envelope (`405 method_not_allowed`), never a CSRF check or body read.
- **Resolved client address.** `PublicApiGuardDecision.ClientAddress` carries the trusted-proxy-aware address and the middleware stores the admitted decision in `HttpContext.Items[PublicApiGuardItems.DecisionKey]`. Endpoint-level content misses use it (socket fallback) so the recorded IP matches the guard's attribution.

### Endpoints

| Endpoint (GET) | Query | Success body |
| --- | --- | --- |
| `/player_api/{playlist-id}` | — | `PlayerApiBaseInfo` |
| `/player_api/{playlist-id}/video_streams` | `page?`, `limit?` | `PlayerApiPage<PlayerApiVideoStreamItem>` |
| `/player_api/{playlist-id}/video_streams/{category-id}` | `page?`, `limit?` | same list, filtered by category |
| `/player_api/{playlist-id}/video_categories` | `page?`, `limit?` | `PlayerApiPage<PlayerApiCategoryItem>` |
| `/player_api/{playlist-id}/audio_streams` | `page?`, `limit?` | `PlayerApiPage<PlayerApiAudioStreamItem>` |
| `/player_api/{playlist-id}/audio_streams/{category-id}` | `page?`, `limit?` | same list, filtered by category |
| `/player_api/{playlist-id}/audio_categories` | `page?`, `limit?` | `PlayerApiPage<PlayerApiCategoryItem>` |
| `/player_api/{playlist-id}/vods` | `page?`, `limit?` | `PlayerApiPage<PlayerApiVodListItem>` |
| `/player_api/{playlist-id}/vods/{category-id}` | `page?`, `limit?` | same list, filtered by category |
| `/player_api/{playlist-id}/vod_categories` | `page?`, `limit?` | `PlayerApiPage<PlayerApiCategoryItem>` |
| `/player_api/{playlist-id}/vod_info/{vod-id}` | — | `PlayerApiVodInfo` (`404` if unavailable) |
| `/player_api/{playlist-id}/series` | `page?`, `limit?` | `PlayerApiPage<PlayerApiSeriesListItem>` |
| `/player_api/{playlist-id}/series/{category-id}` | `page?`, `limit?` | same list, filtered by category |
| `/player_api/{playlist-id}/series_categories` | `page?`, `limit?` | `PlayerApiPage<PlayerApiCategoryItem>` |
| `/player_api/{playlist-id}/series_info/{series-id}` | — | `PlayerApiSeriesInfo` (`404` if unavailable) |
| `/player_api/{playlist-id}/epg/{videostream-id}` | — | JSON array of `PlayerApiProgrammeItem` (`[]` when no EPG) |
| `/player_api/{playlist-id}/short_epg/{videostream-id}` | — | JSON array of `PlayerApiProgrammeItem` (window; `[]` when no EPG) |

Routes carry no `:guid` constraints on content or category ids, so a malformed content id reaches the endpoint's own neutral answer (info/EPG) or an empty page (category filter).

### Wire format

Success responses are plain JSON — no `{ code, message, errors }` envelope — with `Content-Type: application/json; charset=utf-8`, HTTP `200` and `Cache-Control: no-store`. All keys are snake_case (`JsonNamingPolicy.SnakeCaseLower`), every declared key is present with `null` for absent nullable values and `[]` for empty arrays, UUIDs are lower-case hyphenated strings, `DateTimeOffset` values serialize ISO-8601 with offset (UTC as `+00:00`) and `DateOnly` as `yyyy-MM-dd`. The serializer lives in `Fluxy.Application/PlayerApi/Utils/PlayerApiJson.cs` (the public guide's non-enveloped wire precedent); there is no `Fluxy.API/Contracts/PlayerApi` layer.

**Shapes (exact keys):**

- `PlayerApiBaseInfo`: `{ server: { name, host, port, timezone }, subscription: { playlist_id, tariff_plan, status, expiration_date, is_trial, max_connections, active_connections, allowed_output_formats } }`.
  - `server.name` = settings `ServiceName`; `server.timezone` = settings `DefaultTimeZone`; `server.host` = main server row (`MainServer.Id`) `Hostname` when non-blank else its `Ip`, fallback `MainServer.FallbackIp`; `server.port` = main row `Port`, fallback `MainServer.FallbackPort`.
  - `subscription.playlist_id` = stored playlist id; `tariff_plan` = attached plan name or `null`; `status` = `active|trial|expired|blocked` from `SubscriptionStatusComposition.Compose`; `expiration_date` = `ExpireAt` or `null`; `is_trial`/`max_connections`/`allowed_output_formats` = plan-derived values when a plan is attached, stored values otherwise (`max_connections: null` means unlimited); `allowed_output_formats` emits `ts` then `hls`, omitting a disabled format; `active_connections` counts `connection_logs` of the subscription with `ended_at IS NULL`.
- `PlayerApiPage<T>`: `{ items, page, limit, total }`.
- Video item: `{ id, name, logo, epg_channel_id, category_id, has_archive, archive_days, created_at, stream_type, hls_capable }`; `epg_channel_id` resolves through `IEpgChannelIdResolver` when `VideoStreamEpg.Configured`, else `null`; `has_archive = ArchiveDays > 0`; `stream_type` is the frozen lower-case wire name of `VideoStreamType` (`permanent`, `ondemand`, `redirect`, `onlineseries`, `vodplaylist`, `fileplaylist`); `hls_capable` is `true` only when the kind is `Permanent`/`OnlineSeries`/`VodPlaylist`/`FilePlaylist` and the subscription's effective output formats include `Hls`. Existing fields, order, paging, filters and cache TTLs are unchanged.
- Audio item: `{ id, name, logo, category_id, created_at }`.
- Category item: `{ id, name }`.
- VOD/series list item: `{ id, name, category_id, cover_image_url, rating, created_at }` (`cover_image_url = PosterUrl`).
- `PlayerApiVodInfo`: `{ id, name, category_id, genres, cover_image_url, rating, imdb_id, backdrop_url, description, cast, director, release_date, country, created_at }`.
- `PlayerApiSeriesInfo`: same fields plus `episodes` (`[{ id, season, episode, name, imdb_id, image_url, description, release_date, rating }]`) and `created_at`; `country` projects the new `SeriesItem.CountryCode` (`series.country_code`).
- Programme item (canonical for both EPG endpoints): `{ id, channel_id, epg_channel_id, title, lang, start_date, end_date, description, channel_has_archive }`; `id` is the `epg_data` row id, `channel_id` is the raw channel key, `epg_channel_id` equals `EpgXmlTvWriter` / `/epg/{playlistId}` channel ids, `channel_has_archive = ArchiveDays > 0` of the requested stream.

### Pagination, ordering, availability

- `page` defaults to 1 and `limit` to 50 with maximum 200. Parsing is tolerant: absent/empty/unparsable values fall back, below-one falls back, `limit` above 200 clamps. The response echoes normalized values; `total` is the filtered count before paging; pages past the end return empty `items` with the full `total`. No sort parameters exist.
- **Effective bouquets:** plan bouquets (`tariff_plan_bouquets`) when a tariff plan is attached, otherwise the subscription's own bouquets (`subscription_bouquets`). Content is visible only when it belongs to at least one effective bouquet and is returned once (duplicate membership deduplicated).
- **Effective output formats:** the attached tariff plan's `OutputMpegTs`/`OutputHls` flags when a plan is attached, otherwise the subscription's stored `subscriptions.output_formats`; `PlayerApiRepository.GetEffectiveOutputFormatsAsync` applies that precedence once per uncached list response and `hls_capable` combines it with the stream kind. No new endpoint, route, migration or schema change is added.
- **States:** video/audio streams `Running`; VOD/series `Active`; episodes `EpisodeStatus.Active`.
- **Ordering:** lists by `name ASC, id ASC`; categories by `sort_order ASC, id ASC`; episodes by `season ASC, episode ASC, id ASC`; programmes by `start_date ASC, id ASC`.
- **Categories:** distinct `ContentCategory` rows of the endpoint's content type that hold at least one visible active item. Category filter endpoints filter visible items by `category_id`; a malformed/unknown category or one with no visible items answers an empty `200` page, not `404`.
- **Info endpoints (`vod_info`, `series_info`):** a parseable UUID, `Active` status and bouquet visibility are required; otherwise the endpoint records one `UnknownId` failure through the shared best-effort recorder (`Ip` from the guard decision or socket fallback, `SubscriptionData = playlistId`, description `"The player API content was not found."`) and answers the neutral `404 player_api_not_found` with no-store. Endpoint misses do not open a throttle window.
- **EPG:** a parseable UUID for a visible `Running` video stream is required; otherwise neutral `404` + failure row. A visible running stream with no EPG mapping or no `epg_data` rows returns `200 []`. `epg` returns every stored row of the exact `(epg_source_id, epg_channel_key)` pair; `short_epg` returns at most four rows around `TimeProvider.GetUtcNow()`: latest previous (`end_date <= now`), current (`start_date <= now < end_date`) and the earliest two future (`start_date > now`), ordered by start date/id without duplicates, missing slots omitted.

### Caching

- Successful JSON responses are cached in Redis behind `IPlayerApiCache` (`RedisPlayerApiCache`, singleton, one process `SemaphoreSlim` single-flight gate, registered in `AddRedis`). Keys are `fluxy:player:v1:` + lower-case SHA-256 hex over a canonical length-prefixed input of version, response family, playlist id, normalized path identifier (category/stream/vod/series id or empty) and normalized `page`/`limit` (`PlayerApiCacheKey`). There is no host and no content fingerprint; invalidation is TTL-only.
- **TTL:** 60 seconds for base info, `epg` and `short_epg`; 300 seconds for every other response (`PlayerApiCacheTtls`).
- **Fail-open:** an unconfigured/unreachable Redis or a read/write error logs a warning and builds directly; builder exceptions propagate; `null` (content not found) is never cached. The cache is never a negative cache.
- **Guard before cache:** the P0 guard always runs before the controller/cache, so cached non-base responses are never served to expired/blocked or flag-refused subscriptions. Base info accepted for an inactive subscription may be up to 60 seconds stale. HTTP `Cache-Control: no-store` prevents browser/proxy caching.

### Series country migration and `created_at`

One EF migration `AddSeriesCountryCode` adds nullable `series.country_code` (`varchar(2)`); `SeriesEntity`/`SeriesConfiguration`/`SeriesItem` and `SeriesEntity.ToModel()` carry it, the rollback drops the column, and existing admin create/update/read paths stay compatible (no admin field/UI is added). Player API rows project `created_at` from the existing `AuditableEntity` columns on video streams, audio streams, VOD items and series — no `CreatedAt` migration exists.

### No-leak boundary

The public read models are exact allowlists. Source addresses, files, `active_source`, `restream_*`, delay, Enigma2 ids, transcoding profile/server ids, archive server ids, subtitle addresses, episode/series/VOD sources and types, admin/owner/issuer fields, and every secret/settings value other than the documented server name/timezone and subscription output formats are never projected. Unit serializer tests and integration responses assert forbidden keys/values are absent.

### Frontend proxy plumbing

`FluxyFrontend/vite.config.js` keeps `'/player_api'` in `backendPaths`; the P0 owner-approved `PUBLIC_PREFIX_ALLOWLIST` continues to include `/player_api`. P5 adds the browser player UI (`FluxyFrontend/src/features/player/`) which consumes the public Player API through `apiGet`; the audit now recognises `/player_api` as a used proxied prefix (the prefix parser accepts underscores). No new proxy prefix is added (`probe:paths` reports `/player_api` proxied and used by `src/features/player/api.ts`, with `/live`, `/timeshift` still proxied and allowlisted).

### Layering and files

- Core: `Fluxy.Core/PlayerApi/ReadModels/*` (public wire models), `Rows/*` (repository projections), `Interfaces/{IPlayerApiService,IPlayerApiCache}`, `Repositories/IPlayerApiRepository`, `Utils/{PlayerApiLimits,PlayerApiCacheTtls}`; `Fluxy.Core/PublicAccess/**` additive `AllowInactiveSubscription` and decision `ClientAddress`. P5 adds `StreamType`/`HlsCapable` to `PlayerApiVideoStreamItem`, `Type` to `PlayerApiVideoStreamRow`, and `GetEffectiveOutputFormatsAsync` to `IPlayerApiRepository`.
- Application: `Fluxy.Application/PlayerApi/Services/PlayerApiService.cs`, `Utils/{PlayerApiJson,PlayerApiPagination,PlayerApiCacheKey,PlayerApiShortEpgWindow,PlayerApiStreamTypes}.cs`.
- DataAccess: `Fluxy.DataAccess/Repositories/PlayerApiRepository.cs` (selects `Type`, reads effective output formats with the plan/stored precedence), `Infrastructure/Redis/RedisPlayerApiCache.cs`, `Entities/SeriesEntity.cs`/`Configurations/SeriesConfiguration.cs` + `Migrations/*AddSeriesCountryCode`, `ServiceCollectionExtensions` registrations.
- API: `Fluxy.API/Controllers/PlayerApi/PlayerApiController.cs` (unchanged; no new endpoint), `Middleware/{PublicApiEndpointAttribute,PublicApiEndpointMetadata,PublicApiGuardMiddleware,PublicApiGuardItems}.cs`.
- Tests: `tests/Fluxy.UnitTests/PlayerApi/{PlayerApiServiceTests,PlayerApiJsonTests,PlayerApiStreamTypesTests}.cs`, `tests/Fluxy.UnitTests/PublicAccess/*`, `tests/Fluxy.IntegrationTests/PlayerApi/*` (additive `stream_type`/`hls_capable` assertions and plan/stored format precedence).
- Docs: this file; `docs/http-pipeline.md` public-prefix note; `../FluxyFrontend/docs/pages-player.md` and `probes.md` for the browser player.
