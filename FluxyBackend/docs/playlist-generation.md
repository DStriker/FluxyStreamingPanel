# Playlist generation

`GET /playlist/{playlist-id}/{playlist-type?}/{stream-type?}` is the anonymous public playlist
download endpoint. It renders the subscription's visible active content in one of fourteen
consolidated device formats, with absolute public links on the request authority, and caches a
successful rendered body in Redis for five minutes under a fingerprint-keyed entry.

The product spec is `Fluxy/Генерация плейлистов.md`; access control is `Fluxy/Контроль доступа.md`.
P0's public guard protects the `/playlist` prefix, P1 supplies the shared guard-decision
`ClientAddress` holder (`PublicApiGuardItems`) and the failure recorder used here.

## Endpoint and refusal contract

- Route: `/playlist/{playlistId}/{playlistType?}/{streamType?}`, GET only
  (`[Route("playlist")]`, no `:guid` constraints). Other verbs answer the shared status-page
  `405 method_not_allowed` envelope.
- Guard metadata:
  `[PublicApiEndpoint(PublicApiAccessKind.PlaylistId, "playlist_not_found",
  "There is no playlist for this request.")]` with `allowInactiveSubscription: false`.
  The shared P0 guard runs before the controller and the cache. Unknown/malformed playlist ids,
  expired or blocked subscriptions, blacklisted requests, missing required user agents, throttled
  requests and subscription flag/pin denials all answer the same neutral `404` with the body
  `{"code":"playlist_not_found","message":"There is no playlist for this request."}` and
  `Cache-Control: no-store`, recorded by the P0 recorder.
- Defaults: a missing `playlist-type` is `m3u` and a missing `stream-type` is `ts`.
  Both slugs are matched case-insensitively; the canonical lower-case slug and stream type are
  what the body links and the attachment filename use.
- Endpoint-level refusals after the guard — an unknown playlist-type slug, an unknown stream-type
  value, an unavailable capability family, a forbidden stream type or a plan-less MAG-only
  subscription — answer the same neutral `404` envelope with `Cache-Control: no-store` and record
  one best-effort `api_request_failures` row through `IApiRequestFailureRecorder`:
  `Ip = PublicApiGuardItems.DecisionOf(HttpContext)?.ClientAddress` with socket-address fallback,
  `SubscriptionData = playlistId`, description `The requested playlist is not available.`, and
  reason `unknown_id` (unknown slug or stream type) or `auth_failed` (capability or stream type
  forbidden). No new `ApiRequestFailureReason` member exists; no negative response is cached.

## Capability gate

Effective values come from `ISubscriptionRepository.GetPublicAccessAsync(playlistId, …)` (existence
and id) and `GetAsync(id)` (`SubscriptionDetail` / `SubscriptionDerivedValues`):

- **Plan attached** (`Derived != null`): `SupportsM3u = Derived.SupportsPlaylist`,
  `SupportsEnigma2 = Derived.SupportsEnigma2`, output formats = `Derived.OutputFormats`,
  effective bouquets = `Derived.BouquetIds` (ordered by `Bouquet.SortOrder`, then `Bouquet.Id`).
- **Plan-less** (`Derived == null`): the M3U family is available when the subscription carries a
  playlist id (the route that matched one guarantees it), the Enigma2 family only when
  `Enigma2Mac` is present, output formats = stored `OutputFormats`, effective bouquets =
  `detail.BouquetIds` (already ordered by bouquet position).
- `SupportsMag` alone enables neither family.
- The requested stream type must be present in the effective output formats
  (`OutputMpegTs` → `ts`, `OutputHls` → `hls`); a forbidden stream type is `auth_failed`.

## Consolidated catalog (14 slugs, 16 product bullets)

Formats were documented from the Xtream_main reference at commit
`e39f9e085e73318d5e3208063889e63ac332efa1` (`database.sql` `devices` templates and
`functions.php` `GenerateList`, GPL-3.0). **No code or asset was copied**; only the documented
record/header/footer structures are reproduced. Identical device structures were merged, so all
sixteen product-spec bullets map to a slug:

| Bullet | Slug | Family | Extension | Content-Type |
| --- | --- | --- | --- | --- |
| M3U | `m3u` | M3U | `.m3u` | `audio/x-mpegurl; charset=utf-8` |
| M3U Short | `m3u_short` | M3U | `.m3u` | `audio/x-mpegurl; charset=utf-8` |
| Enigma2 OE 1.6 | `enigma2_oe16` | Enigma2 | `.tv` | `text/plain; charset=utf-8` |
| Dreambox OE 2.0 | `dreambox_oe20` | Enigma2 | `.tv` | `text/plain; charset=utf-8` |
| GigaBlue | `gigablue` | Enigma2 | `.tv` | `text/plain; charset=utf-8` |
| Octagon | `octagon` | Enigma2 | `.feed` | `text/plain; charset=utf-8` |
| StarLive v3 | `starlive_v3` | M3U | `.txt` | `text/plain; charset=utf-8` |
| Ariva | `starlive_v3` | M3U | `.txt` | `text/plain; charset=utf-8` |
| StarLive v4 | `starlive_v4` | M3U | `.txt` | `text/plain; charset=utf-8` |
| StarLive v5 | `starlive_v5` | M3U | `.json` | `application/json; charset=utf-8` |
| WebTV List | `webtv_list` | M3U | `.txt` | `text/plain; charset=utf-8` |
| Spark | `spark` | M3U | `.xml` | `application/xml; charset=utf-8` |
| Geant / Starsat / Tiger | `gst` | M3U | `.txt` | `text/plain; charset=utf-8` |
| Fortec999 / Starport | `ipset_cfg` | M3U | `.cfg` | `text/plain; charset=utf-8` |
| Sunplus | `ipset_cfg` | M3U | `.cfg` | `text/plain; charset=utf-8` |
| Zorro | `zorro` | M3U | `.cfg` | `text/plain; charset=utf-8` |

Catalog order is the table order. All fourteen formats emit all four content kinds (video
streams, audio streams, on-demand videos, series episodes), matching the reference's single
`channels` loop.

### Record structures

Common rules: CRLF line endings; names, groups and logos are trimmed and CR/LF runs collapse to a
single space; M3U attribute values replace `"` with `'`; XML values are sanitized of
XML-1.0-invalid characters and entity-escaped; JSON is serialized with `JsonSerializer`. URLs are
the absolute public link (`{baseUrl}{relativeLinkPath}`). An empty content list still emits the
format's valid empty body (header/footer or empty array).

- `m3u`: `#EXTM3U\r\n`, then
  `#EXTINF:-1 tvg-id="{epg}" tvg-name="{name}" tvg-logo="{logo}" group-title="{group}",{name}\r\n{url}\r\n`.
  Every attribute is present; absent values are empty strings.
- `m3u_short`: `#EXTM3U\r\n`, then `#EXTINF:-1,{name}\r\n{url}\r\n`.
- Enigma2 family (`sid` = stored `Enigma2Sid` when non-blank, otherwise the reference default
  `:0:1:0:0:0:0:0:0:0:`; `{url#:}` = the URL with every `:` replaced by `%3A`; each record ends
  `#DESCRIPTION {name}\r\n`):
  - `enigma2_oe16`: header `#NAME {Enigma2BouquetName}\r\n`; `#SERVICE 4097{sid}{url#:}`.
  - `dreambox_oe20`: header `#NAME {Enigma2BouquetName}\r\n`; `#SERVICE {esr}{sid}{url#:}` where
    `esr` is `1` for live video/audio (including OnDemand/Redirect) and `4097` for
    VOD/episodes.
  - `gigablue`: header `#NAME {Enigma2BouquetName}\r\n`; fixed
    `#SERVICE 4097:0:1:0:0:0:0:0:0:0:{url#:}` for every record.
- `octagon`: `[TITLE]\r\n{name}\r\n[URL]\r\n{url}\r\n[DESCRIPTION]\r\nIPTV\r\n[TYPE]\r\nLive\r\n`.
- `starlive_v3`: `{name},{url}\r\n` (StarLive v3 and Ariva).
- `starlive_v4`: `{name} {url}\r\n`.
- `starlive_v5`: compact JSON
  `{"iptvstreams_list":{"@version":1,"group":{"name":"IPTV","channel":[{"name":"…","icon":"…","stream_url":"…","stream_type":0}]}}}`;
  `icon` is the logo or `""`.
- `webtv_list`: per record `Channel name:{name}\r\nURL:{url}\r\n`, then one footer
  `[Webtv channel END]\r\n`.
- `spark`: `<?xml version="1.0"?>\r\n<webtvs>\r\n`, per record
  `<webtv title="{name}" urlkey="0" url="{url}" description="" iconsrc="{logo}" iconsrc_b="" group="0" type="0" />\r\n`,
  then `</webtvs>\r\n`.
- `gst`: `I: {url} {name}\r\n`.
- `ipset_cfg`: `IPTV: { {name} } { {url} }\r\n` (Fortec999 / Starport / Sunplus).
- `zorro`: header `<NETDBS_TXT_VER_1>\r\n`, then
  `IPTV: { {name} } { {url} } -HIDE_URL\r\n`.

`Enigma2BouquetName` is `ApplicationSettingsSnapshot.Enigma2BouquetName` read from the settings
snapshot.

## Content selection, ordering and stream-type fallback

- Content is read `AsNoTracking` by `PlaylistRepository` over the bouquet membership tables
  joined to `video_streams`, `audio_streams`, `vod_items`, `series` and `series_episodes`,
  filtered to the subscription's effective bouquets and to visible states: streams `Running`,
  VOD/series/episodes `Active`.
- Traversal: effective bouquets in bouquet order; inside each bouquet the fixed kind order
  **video → audio → VOD → series**, each kind in bouquet junction order (`SortOrder`, then
  content identifier). A series expands to its active episodes ordered season, episode,
  identifier.
- The first occurrence of a content identifier wins; duplicates across bouquets are skipped
  preserving first-occurrence order. A series is a content identifier for deduplication and
  contributes its episodes once.
- Names: video/audio/VOD/series use the stored name; an episode uses `Episode.Name` when
  non-blank, else `{Series.Name} S{season:00}E{episode:00}`. Group is the content's category name;
  logo is video/audio `LogoUrl`, VOD/series `PosterUrl`, episode `ImageUrl` falling back to the
  series poster. `tvg-id` is `IEpgChannelIdResolver.Resolve(EpgSourceId, EpgChannelKey)` for a
  video stream with `HasEpg` (`VideoStreamEpg.Configured`), empty otherwise — identical to the
  channel id emitted by `EpgXmlTvWriter` and `GET /epg/{playlistId}`.

### D22 link fallback

Links: `/live/{playlist-id}/{stream-id}/{stream-type}`, `/audio/{playlist-id}/{stream-id}/{stream-type}`,
`/vod/{playlist-id}/{vod-id}`, `/series/{playlist-id}/{episode-id}` (all IDs lower-case
route-safe values; no query string).

- Video `Permanent`: the requested `ts` or `hls`.
- Video `OnDemand`, `OnlineSeries`, `VodPlaylist`, `FilePlaylist` and audio `OnDemand`: `ts`
  only (an `hls` request falls back to `ts`).
- Video `Redirect` and audio `Redirect`: the stream's original type — `hls` when the first source
  URL's path (ignoring query and fragment, case-insensitive) ends `.m3u8`, otherwise `ts`. The
  requested type does not override it.
- VOD and episode links carry no stream-type segment and the entry's stream type is null.
  An `hls` playlist may therefore contain mixed effective stream types.

No source URL, restream setting, active source, transcoding/server reference, or secret is
projected or rendered. `Enigma2Sid` is rendered only by the Enigma2-family templates that use it
(Enigma2 OE 1.6 and Dreambox OE 2.0); the other templates - GigaBlue (fixed service reference),
Octagon (Enigma2-family, but its template has no service-reference field), and every M3U-family
format - never emit it.

## Authority, headers, filename and cache

- **Base URL**: `PublicApiRequestAuthority` resolves `scheme://authority`. The request `Host`
  (with port) and `Request.Scheme` are the truth. First-comma `X-Forwarded-Host` /
  `X-Forwarded-Proto` are used only when the immediate socket peer matches
  `PublicApi:TrustedProxies` (same IP/CIDR normalization as `PublicApiClientAddress`); untrusted
  forwarded headers are ignored. An invalid forwarded host falls back to the request Host; an
  invalid forwarded protocol falls back to the request scheme; an absent Host falls back to
  `MainServer.FallbackIp:MainServer.FallbackPort`. Forwarded host values must look like a host
  with an optional port (letters, digits, dots, dashes, brackets, colons), so a header cannot
  inject a path, whitespace or CR/LF into a link. This helper builds playlist links only and
  does not change the pipeline's TLS/redirect behaviour. In dev/preview the Vite proxy presents
  the backend target as the authority for public prefixes (`changeOrigin: true`) and forwards
  the target's scheme in `X-Forwarded-Proto`, so links point at `http://localhost:5159` (the
  backend) rather than the Vite origin; `/auth`, `/admin`, `/reseller` and `/client` keep the
  frontend Host and `X-Forwarded-Proto: https` so cookies/CSRF/same-origin behaviour is unchanged.
  Production keeps the plain request Host or trusted `X-Forwarded-Host`/`X-Forwarded-Proto`
  recipe behind its reverse proxy.
- **Success response**: HTTP `200`, the catalog media type with `charset=utf-8`,
  `Content-Disposition: attachment; filename="{asciiName}"; filename*=UTF-8''{encodedDisplayName}`
  and `Cache-Control: no-store`. The filename pattern is
  `{serviceSegment}-{playlistId}-{canonicalSlug}-{streamType}{ext}` (canonical lower-case slug and
  stream type and catalog extension even when the request matched case-insensitively). The
  service segment comes from `ApplicationSettingsSnapshot.ServiceName` normalized by
  `PlaylistFileName`: Unicode letters/digits (combining marks preserved) are kept, every other
  character run collapses to one hyphen, the segment is trimmed and capped at 60 scalars / 120
  UTF-8 bytes, and a blank/punctuation-only/unrepresentable name falls back to `fluxy`. The
  quoted `filename` is the ASCII fallback (ASCII letters/digits in the service segment, `fluxy`
  when the name has no ASCII letters/digits); `filename*` carries the display name with non-ASCII
  text percent-encoded per RFC 5987. No quotes, backslashes, path separators, CR/LF or control
  characters survive sanitization. The service name affects only the filename, never the body or
  its fingerprint/cache key.
- **Refusals**: the neutral `404` `{ code, message }` envelope with `Cache-Control: no-store`.

### Fingerprint and cache

- `PlaylistFingerprint` (Application) is the lower-case SHA-256 hex over a canonical
  length-prefixed sequence of the built document's output-affecting values in final order:
  version tag, playlist id, canonical slug, requested stream type, `Enigma2BouquetName`, then for
  each ordered entry its kind, content id, name, category, logo, EPG channel id, Enigma2Sid,
  effective stream type, relative link path, season and episode. Null is distinct from empty.
  Source-only or restream changes do not alter the output and are not part of the document, so
  they do not move the key. `ServiceName` is not in the fingerprint or cache key: it only drives
  the per-request attachment filename, so renaming the service leaves the cached body/key intact.
- Cache key: `fluxy:playlist:v1:` + lower-case SHA-256 hex over version, base URL (scheme and
  authority including port), playlist id, canonical slug, effective requested stream type and
  fingerprint. Different hosts or schemes never share an entry.
- `RedisPlaylistCache` (DataAccess singleton) uses a process-level `SemaphoreSlim` single-flight
  gate, a **300-second** TTL (`PlaylistCacheTtl`), fails open on read/write failures with a
  warning log (the body is still rendered), and propagates builder exceptions. Only successful
  rendered strings are stored; refusals never call the cache, so nothing is negatively cached.
- The document is built per request to compute the fingerprint, so a content/config edit moves
  the key immediately; cache hits skip only rendering. Old keys expire by TTL. The guard runs
  before the controller/cache, so a subscription that became expired or blocked is refused
  before a cached body can be read.

## Proxy and module layout

- `FluxyFrontend/vite.config.js` `backendPaths` includes `'/playlist'`; the P0
  `PUBLIC_PREFIX_ALLOWLIST` in `FluxyFrontend/scripts/api-paths-audit-core.mjs` already contains
  `/playlist`, and `npm run probe:paths` reports it proxied and allowlisted. `scripts/vite-proxy-core.mjs`
  marks every public prefix (and `/c`) as backend-authority (`changeOrigin: true` + target scheme
  in `X-Forwarded-Proto`) and leaves `/auth`, `/admin`, `/reseller`, `/client` on the frontend Host.
- Core: `Fluxy.Core/Playlists/{Enums,Models,Outcomes,Interfaces,Repositories,Rows,Utils}` —
  catalog descriptors, document/entry/request/outcome models, the repository/cache/service
  contracts, row projections, `PlaylistFormatCatalog`, `PlaylistStreamTypes` and
  `PlaylistCacheTtl`.
- Application: `Fluxy.Application/Playlists/{Services,Utils}`
  (`PlaylistService`, `PlaylistCapability`, `PlaylistDocumentBuilder`, `PlaylistFingerprint`,
  `PlaylistCacheKey`, `PlaylistRenderer`, `PlaylistText`) and
  `Fluxy.Application/PublicAccess/Utils/PublicApiRequestAuthority`.
- DataAccess: `PlaylistRepository` and `RedisPlaylistCache`, registered in
  `AddDataAccess` / `AddRedis`.
- API: `Fluxy.API/Controllers/Playlist/PlaylistController`.
- No EF migration: P2 reads existing tables and writes nothing.
- `/live`, `/audio`, `/vod`, `/series` links are forward-compatible P3 route shapes; no relay or
  player controller exists in P2.
