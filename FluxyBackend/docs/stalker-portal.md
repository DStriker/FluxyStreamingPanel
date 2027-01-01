# Stalker portal (P4)

P4 implements the Stalker/MAG portal protocol at `GET /portal`, the per-MAC Redis session
state machine, the ITV/VOD/series/watchdog/stb actions, `MagSettings`/`MagEvent` integration,
per-MAC favorites and device settings, `create_link` with atomic `PlayToken` rotation, STB
device-id enforcement, the owner-approved Xtream_main `/c/` frontend, and `/portal` + `/c`
proxy plumbing.

## Licence, provenance and legal risk (read first)

`FluxyBackend/Fluxy.API/wwwroot/c/` contains the Xtream_main portal frontend copied **as-is**
from commit `e39f9e085e73318d5e3208063889e63ac332efa1` (`dbuentello/Xtream_main`, path
`wwwdir/c`, 4,673 files) under the owner decision of **2027-01-01**.

- **The copied portal frontend is GPL-3.0.** Fluxy's repository root is Apache-2.0. GPL-3.0 is
  copyleft and incompatible with distributing the combined work as Apache-2.0-only. **Legal
  review is required before distribution.** The upstream `LICENSE` was preserved verbatim
  (35,281 bytes, SHA-256 `EB5C8A6507AE3B4D9B36E5028348AEB475E752FA851CC29769EE2217EF5B1AE6`);
  it was observed to contain conflict-marker / Unlicense-looking fragments that legal counsel
  must confirm.
- Only `wwwdir/c` plus the repository-root `LICENSE` were copied. No Xtream_main PHP/backend or
  other repository paths are present.
- Exactly **one line** was modified: `wwwroot/c/xpcom.common.js` line 399 changes the API base
  from `this.portal_protocol+'://'+this.portal_ip+'/portal.php'` to `this.ajax_loader = '/portal'`.
- `wwwroot/c/LICENSE`, `NOTICE` and `PROVENANCE.md` record the source repo/commit/paths, owner
  decision, modification list, third-party sub-assets (`template/`, `external/`) and the legal
  warning.
- `/c/` is served by the API as static files from `wwwroot/c` (`PhysicalFileProvider`,
  `UseDefaultFiles`/`UseStaticFiles` with `RequestPath="/c"`), ordered after CORS and HTTPS
  redirection and before authentication/authorization/public guard/MVC: `/c` redirects 302 to
  `/c/`; `index.html` is `Cache-Control: no-store`; other assets are
  `public, max-age=3600`; there is no directory listing, no SPA fallback, no auth and no P0 guard
  (`/c` is not in `PublicApiPaths`, not in Vite `backendPaths`, and not in
  `PUBLIC_PREFIX_ALLOWLIST`).
- `get_modules` advertises only `tv`, `vclub`, `sclub` and no external modules, so the copied
  `index.html` external-module fallback is never reached. Compatibility stubs (`get_localization`,
  `get_tv_aspects`, `get_storages`, `get_preload_images`, `check_portal_status`,
  `remote_pvr/get_active_recordings`, favorites/sidebar helpers) keep the frontend bootable
  without expanding the product contract.

## P0 guard integration and no-oracle handshake

- `PublicApiAccessKind.Portal = 5` is appended; `/portal` was already in `PublicApiPaths`.
  `PublicApiEndpointMetadata` shape is unchanged and `PortalController` carries
  `[PublicApiEndpoint(Portal, "portal_not_found", "The requested portal resource was not found.")]`.
- The middleware reads for Portal: MAC from query `mac` or cookie `mac`; token from
  `Authorization: Bearer` or cookies `token`/`access_token` (never a query token);
  `PortalType`/`PortalAction` from query `type`/`action` lower-cased; `PortalDeviceId` from
  query `device_id` trimmed then `sn` trimmed. Existing kinds are unchanged.
- `PublicApiAccessResolver` has a Portal branch that **classifies suspiciousness only** and
  never denies for subscription status/flag state: handshake is suspicious when the MAC is
  missing/malformed/unknown and always allowed; non-handshake is suspicious for missing/malformed
  MAC/token, missing/mismatched session hash, pending token for a non-`get_profile` action, or a
  strict STB mismatch/missing identity. Redis inspection `Unavailable` is treated as
  not-suspicious (the endpoint still fails closed). `PublicApiAccessOutcome.OpenSuspiciousWindow`
  is consumed by `PublicApiGuard`, which calls `ObserveAsync(clientAddress, openWindow:
  access.OpenSuspiciousWindow)`; existing kinds always pass false.
- Guard refusals (blacklist, required User-Agent, throttle/ban) keep the neutral
  `404 portal_not_found` JSON envelope with `Cache-Control: no-store`. `AccessParameterOf` for
  Portal returns `MagMac` only, so failure rows never carry a Bearer token.
- Handshake always returns `{"js":{"token":"<64 hex>","random":"<32 hex>","not_valid":0}}`,
  status 200 JSON no-store, regardless of MAC validity or subscription status. A valid/existing
  MAC rotates the session; an invalid/unknown MAC stores nothing, records one best-effort
  `auth_failed` row with the route MAC (never a token), and leaves the guard classification to
  open the suspicious window.

## Redis token/session store

- `PortalOptions` binds section `Portal`; `Portal:TokenTtlMinutes` defaults to 1440 (24 h) and is
  sliding. The option is validated at startup and clamped to `1..525600` minutes so an extreme
  configured value never overflows `TimeSpan`. Tokens are 32 CSPRNG bytes as 64 lower-case hex
  chars; handshake `random` is 16 bytes as 32 lower-case hex chars.
- Key: `fluxy:portal:session:<canonicalMac>` as a Redis hash with fields
  `hash` (SHA-256 hex of token), `state` (`pending`|`profiled`), `stb` (SHA-256 hex of bound
  device identity or empty) and `sub` (the subscription id that issued the handshake). The
  plaintext token is never stored or logged.
- `IPortalSessionStore` (`RedisPortalSessionStore` singleton):
  - `RotateAsync` — atomic Lua `HSET` (including `sub`) + `PEXPIRE`; last handshake wins; old
    token invalid at once.
  - `InspectAsync` — read-only classification used by the guard; a session whose `sub` differs
    from the resolved subscription is classified suspicious.
  - `UseAsync` — C# constant-time hash check then Lua CAS: pending + non-`get_profile` deletes the
    key (`Annulled`); profiled returns profiled with the bound device hash **without refreshing
    TTL**; mismatched token returns invalid without deleting the current key.
  - `ActivateProfileAsync` — Lua CAS: pending → profiled binds the device hash (preserving `sub`)
    and refreshes TTL; an already-profiled matching session is a TTL refresh; a rotated/mismatched
    hash is invalid.
  - `RefreshAsync` — refreshes the TTL only for a matching `profiled` session; the service calls it
    only after policy/STB/action validation succeeds. Policy denials, pending misuse and unknown
    actions never extend the session.
  - `DeleteIfCurrentAsync` — Lua delete only when the stored hash matches **and state is still
    `pending`**; used to annul a pending token on profile STB/policy failure and never deletes a
    session that a concurrent request just activated (nor a newer rotated token).
- Sessions are bound to the subscription identifier that issued the handshake. Deleting and
  recreating a subscription with the same MAC produces a new id, so the old token fails
  `Authorization failed.` until a fresh handshake; changing/removing the MAC likewise cannot reuse
  a session bound to another subscription.
- Redis outage: handshake still returns a token without storing it (logged warning); validation/
  profile/actions fail closed `Authorization failed.`; never a 500. Redis flush/restart drops
  sessions (no DB token table; single-node Redis design).

## Endpoint responses and action contract

All success bodies are `{"js": ...}` with `application/json; charset=utf-8` and
`Cache-Control: no-store`. Non-handshake auth/token/MAC/pending-misuse/unavailable failures are
`200 text/plain; charset=utf-8` `Authorization failed.`; authenticated policy/STB denials are
`200 text/plain` `Access denied.`. Unknown type/action on a valid token answers neutral
`404 portal_not_found` JSON plus one best-effort `unknown_id` row. Token/MAC/policy failure rows
reuse existing `ApiRequestFailureReason` members (`AuthFailed` for token/MAC/STB/unavailable,
the P0 reasons for subscription/flags); no new failure reason, permission or package is added.

Request: `GET /portal?type=&action=...` plus action parameters. **Action table** (full wire
fields live in the implementation and integration fixtures):
- `stb`: `handshake`, `get_profile`, `get_modules`, `get_main_info`, `set_volume`,
  `set_locale`, `set_parent_password`, `get_settings_profile`; compatibility `get_localization`,
  `get_tv_aspects`, `get_storages`, `get_preload_images`, `check_portal_status`.
- `itv`: `get_genres`, `get_ordered_list`, `get_all_channels`, `create_link`, `get_short_epg`,
  `get_epg_info`, `set_fav`, `get_fav_ids`, `get_all_fav_channels`.
- `vod`: `get_categories`, `get_ordered_list`, `create_link`, `get_abc`, `get_years`,
  `get_genres_by_category_alias`, `set_fav`, `del_fav`.
- `series`: `get_categories`, `get_ordered_list` (with `movie_id` episode drill-down),
  `get_episodes`, `create_link`, `get_abc`, `get_years`, `get_genres_by_category_alias`,
  `set_fav`, `del_fav`.
- `watchdog`: `get_events`, `confirm_event`.
- `remote_pvr`: `get_active_recordings` compatibility.
- Lists use effective bouquets (`Derived?.BouquetIds ?? BouquetIds`), visible running/active
  content, `p` page size 14, response `{data,total_items,cur_page,selected_item:0}`; content
  projections expose no source/admin/private fields. EPG items use `ch_id` = stream id and the
  installation default time zone; channel-id parity calls `IEpgChannelIdResolver`.

### Second-stage state machine and profile

A token starts `pending`; the first request after handshake must be `stb/get_profile`. Only
`type=stb` with `action=get_profile` enters the profile branch and counts as `get_profile` for the
state machine; a pending token used for any other action (including a wrong/missing `type` with
`get_profile`) is annulled and answers `Authorization failed.`. A profiled token calling a
wrong/missing-type `get_profile` or any unknown type/action gets the neutral
`404 portal_not_found` JSON envelope plus one `unknown_id` row. `get_profile`
resolves MAC policy through `IPublicApiAccessResolver` with `AllowInactiveSubscription = true`
(skips only status denial, still enforces IP/UA allowlists, country/ISP locks and pins); expired
or blocked subscriptions still receive the profile with `status = 1` and `block_msg`
(`"Subscription expired."` / `"Account blocked."`), while content actions answer `Access denied.`.

Profile payload includes the frozen field set: `id=1`, `name="MAG Device"`, `mac`, `status`,
`block_msg`, `hd`, `locale` (device setting or `en_GB.utf8`), `default_locale`, `stb_lang`,
`default_timezone` (application default time zone), lower-case `allowed_stb_types` /
`allowed_recording_stb_types`, `strict_stb_type_check`, watchdog/timeslot defaults,
`playback_limit`, `recording_max_length`, `max_local_recordings`, logo/category/security flags,
`theme` (mapped to `default|digital|emerald|cappuccino|ocean_blue`), `default_container`
(`mpeg-ts`|`hls`), `storages:[]`, `parent_password` (device setting or `""`) and the remaining
D3 defaults. `get_modules` returns `tv,vclub,sclub` and the theme template. `get_main_info`
returns id/name/mac/status/phone/`end_date`/`tariff_plan`. `get_localization` returns `{}`.
`get_settings_profile` returns stored volume/locale/parent PIN/settings-profile object plus
default container and playback limit.

### MagSettings mapping

Read from `ISettingsSnapshotProvider.MagSnapshot`:
- `AllowedStbTypes` / `AllowedRecordingStbTypes` → lower-case profile arrays.
- `PlaybackLimit`, `RecordingMaxLengthMinutes`, `MaxLocalRecordings` → profile/settings fields.
- `StrictSecurity` → `strict_security` / `strict_stb_type_check`.
- `ShowChannelLogos` → channel `logo` empty when false; `ShowPreviewLogos` → VOD/series/episode
  `cover`/`screenshot_uri` empty when false.
- `ShowAllCategories` → profile field and category lists (true lists every category of the type;
  false only categories with at least one visible item).
- `DefaultTheme` → profile `theme` and `get_modules.template`; `DefaultContainer` → profile and
  `get_settings_profile` wire value (it does not change `create_link` URL shape).

### Favorites and device settings

- `itv/set_fav&fav_ch=csv` replaces that MAC's ITV favorites with visible running stream ids
  (invalid/foreign ids ignored); `get_fav_ids` returns visible saved ITV ids;
  `get_all_fav_channels` returns favorite channel items; ordered lists honour `fav=1`.
  VOD/series `set_fav`/`del_fav&video_id` add/remove one visible item and return `true`
  (unknown/hidden/foreign id is a no-op `true` for both set and delete). Favorites are per
  canonical MAC, never subscription FK.
- Concurrent writes are conflict-safe: device settings use one atomic
  `INSERT ... ON CONFLICT (mac) DO UPDATE` merge (absent fields keep stored values), favorite adds
  use idempotent `INSERT ... ON CONFLICT (mac, content_kind, content_id) DO NOTHING`, and favorite
  replace is serialized per `(mac, kind)` with a transaction-scoped advisory lock around
  delete + conflict-safe inserts. Concurrent `set_volume`/`set_locale` or `set_fav` requests both
  succeed (`js:true`) and never surface a unique-violation 500.
- `set_volume` (0..100), `set_locale` (1..35 chars), `set_parent_password` (equal non-blank
  `pass`/`repeat_pass`, 1..64 chars) persist per MAC and return `js:true`/`js:false`; invalid
  input is not persisted. PINs are low-security device PINs, never logged, never reused for
  account auth.

## `create_link`, PlayToken rotation and STB enforcement

- `cmd` is validated by shape only and never fetched: absolute `http`/`https`, no userinfo,
  query or fragment, path exactly `/ch/{guid}` (itv), `/vod/{guid}` (vod) or
  `/episode/{guid}` (series) matching the requested type, host localhost/loopback/request
  authority/main server IP/hostname/name. The request authority is the same trusted-proxy-aware
  authority used to build the returned URL (`X-Forwarded-Host` is honoured only from a configured
  trusted proxy; an untrusted forwarded header is ignored). The target must be visible
  active/running; otherwise `{js:{error:"nothing_to_play"}}`.
- On success a fresh 32-byte CSPRNG token (64 hex) is written with one atomic
  `UPDATE subscriptions SET play_token=..., updated_at=... WHERE id=...` through
  `ISubscriptionRepository.SetPlayTokenAsync` (immediate `ExecuteUpdate`, last-wins). The URL
  is built from `PublicApiRequestAuthority.Resolve` (trusted-proxy aware) as
  `/live/{mac}/{streamId}?play_token=` / `/vod/{mac}/{vodId}?play_token=` /
  `/series/{mac}/{episodeId}?play_token=` and returned as `{js:{cmd, storage_id:0}}`. No token is
  logged; no connection/limit is opened by `create_link`. Old links fail neutral 404 through P3a/
  P3c MAC+`play_token` verification; playlist-id links without a token are unaffected.
- `Subscription.StbDeviceId` is nullable `varchar(128)`, wire `stbDeviceId`, admin-only:
  `POST /admin/subscriptions` accepts it, `PATCH` is three-state (absent keeps, empty clears,
  trimmed non-blank replaces, max 128), `GET /admin/subscriptions/{id}` returns it. Reseller and
  client surfaces and React forms are unchanged; value is never auto-pinned from portal requests.
- Effective strict lock: plan `StrictStbDeviceId` when a plan is attached, else stored
  `IsStbLock`. Presented identity at `get_profile`: `device_id` trimmed, falling back to `sn`
  trimmed. With strict=true: null/blank configured id, missing presented id or non-exact match
  denies `Access denied.`, `auth_failed`, and annuls the pending token; a match binds SHA-256 of
  the trimmed identity into the session. With strict=false the check is skipped and the
  subscription is never written (a presented id may be bound best-effort for later re-checks).
  Profiled actions re-check the then-effective strict lock against the bound hash and any
  supplied identity and deny `Access denied.`/`auth_failed` without exposing the expected id.
  Handshake never checks or carries the identity.

## Watchdog `MagEvent` mapping

`IMagEventRepository` adds `GetNextUnconfirmedAsync(subscriptionId, exceptEventId)` (oldest
`NotConfirmed` by `created_at, id`) and `ConfirmAsync(subscriptionId, eventId)` (immediate
`ExecuteUpdate`, idempotent, subscription-scoped, no oracle). No schema/status/permission change.

`watchdog/get_events` returns the next unconfirmed event excluding `event_active_id`, mapping:
- `SendMessage` → `send_msg` with message/flags/`send_time`, `need_confirm:1`; remains
  `NotConfirmed` until `confirm_event`.
- `PlayChannel` → `play_channel`, `msg` = 1-based all-channel number when the target stream is
  visible/running; an invisible target is confirmed and skipped; `need_confirm` is forced `0` and
  the event is confirmed on delivery.
- `ReloadPortal` → `reload_portal`, `RebootDevice` → `reboot`, `ClosePortal` → `cut_off`,
  `ResetStbLock` → `cut_on`; all non-`SendMessage` events answer `need_confirm:0` regardless of
  the stored `NeedConfirm` flag and are atomically marked `Confirmed` on delivery (single-use);
  `send_msg` alone stays `NotConfirmed` until `confirm_event`.
- Non-confirm events are atomically marked `Confirmed` on delivery (single-use); empty returns
  `{data:{msgs:0}}`. `watchdog/confirm_event` parses `event_active_id`, calls `ConfirmAsync` and
  always returns `js:true` for valid/idempotent/unknown/foreign ids without leaking existence.

## Schema and migration

One migration `AddPortalState` adds:
- `subscriptions.stb_device_id varchar(128) NULL`;
- `portal_favorites` (UUID PK, `mac varchar(17)`, `content_kind smallint` Itv=1/Vod=2/Series=3,
  `content_id uuid`, audit, unique `(mac, content_kind, content_id)`, lookup `(mac, content_kind)`);
- `portal_device_settings` (UUID PK, unique `mac`, nullable `volume smallint` 0..100 check,
  `locale varchar(35)`, `parent_password varchar(64)`, `settings_profile jsonb`, audit).
`Down` drops the device settings, favorites, then the subscription column. No token table, no
MagEvent/PlayToken schema change, no second migration; `has-pending-model-changes` reports none.

## Proxy plumbing

- Frontend `vite.config.js`: `/portal` is in `backendPaths` (and `PLAIN_PASS_THROUGH_PATHS` in
  `scripts/vite-proxy-core.mjs`); `/c` has a dedicated proxy entry **outside** `backendPaths`
  with no Accept bypass and is never in `backendPaths` or `PUBLIC_PREFIX_ALLOWLIST`.
  `probe:paths` audits the API prefix list and now also asserts the `/portal`/`/c` plumbing
  invariants.
- Production reverse proxies route `/portal` and `/c/` to the API; `/c/` must never fall through
  the SPA fallback. See `http-pipeline.md` and `FluxyFrontend/docs/api-same-origin.md`.

## Non-goals and security notes

P5 player/archive UI, React portal UI, React admin STB form, remote/multi-node state, token DB
store, new packages, new permissions or failure reasons, Xtream_main PHP/backend copying,
audio problem journal and per-connection kill are out of scope. Tokens are never logged or put in
failure rows (except the intended `play_token` query returned by `create_link`), all portal
responses are no-store, and error bodies are generic.
