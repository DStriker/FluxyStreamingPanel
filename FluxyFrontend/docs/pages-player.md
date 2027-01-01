> Part of the FluxyFrontend AGENTS.md instruction set - read on demand. Back to [AGENTS.md](../AGENTS.md).

## The online player

P5 `browser-player` adds a shared online player to all three role cabinets (`Admin`, `Reseller`, `Client`) over the existing public Player API and the existing P3a/P3b live and P3c archive endpoints. No backend route, migration or streaming behavior was added; the only backend change is two additive public Player API fields (`stream_type`, `hls_capable`) documented in `FluxyBackend/docs/player-api.md`.

### Dependency: pinned hls.js@1.7.5

- `package.json` carries exact `"hls.js": "1.7.5"` (no caret/tilde); `package-lock.json` was updated with `npm install --save-exact hls.js@1.7.5` and carries the tarball `https://registry.npmjs.org/hls.js/-/hls.js-1.7.5.tgz` (shasum `43ac4c1ee623f1641b59fb9adc43423ea5e11038`, license Apache-2.0). Owner approval recorded 2027-01-01.
- No other package was added and no native MPEG-TS player (`mpegts.js` or any fallback) exists. `npm ls hls.js` reports `hls.js@1.7.5`.
- The library is imported dynamically **inside the playback effect only** (`VideoStage.tsx`: `import('hls.js')`); module-scope use is `import type Hls from 'hls.js'` only. Vite's manual chunks give it its own lazy `vendor-hls` chunk, so it is fetched only when playback starts. Node `probe:render` never runs effects, so hls.js is never loaded or executed there.
- `Hls.isSupported()` is checked before any preflight fetch, Hls instance or archive manifest playback; a false result shows `player.unsupported` and opens no session/connection.

### Routes, rail and pages

- `/admin/player`, `/reseller/player`, `/client/player` are generated from `src/utils/navigation.ts` (`flatItems`/`sectionRoutes`) and guarded by the existing `RequireAuth` area guards; there is no extra route or permission gate.
- A `player` item (`nav.items.player`: `Online player` / `Онлайн плеер`, `PlayCircleOutlined`) sits immediately after `dashboard` in every role's `overview` group.
- `src/pages/{admin,reseller,client}/PlayerPage.tsx` are thin role wrappers that render the shared `features/player/components/PlayerScreen` with `role="Admin"|"Reseller"|"Client"`. The page card title is always `player.title` (`Online player` / `Онлайн плеер`), visible in loading, error and empty states through the `page-card` card.

### URL state and role-scoped subscription picker

- URL state is validated with `parsePlayerUrlState`/`writePlayerUrlState`: `subscriptionId` (UUID), `categoryId` (UUID or `*`/absent = all), `streamId` (UUID). Invalid values are removed; a `playlistId` query parameter is ignored and removed on any write. Accepted UUIDs are canonicalised to lowercase at every parse, write and selection boundary, and an uppercase UUID in the address is rewritten to lowercase and used in canonical form for API paths, comparisons, deep-search and `Select` values.
- **The playlist id is never taken from the URL.** It is always derived from the selected subscription row or detail returned by the role's own subscription API:
  - Admin: `GET /admin/subscriptions` (paged/searchable, any subscription) and `GET /admin/subscriptions/{id}`; `viewSubscriptions` governs both, and a missing permission shows the localized refusal in the picker while the page stays role-guarded.
  - Reseller: `/reseller/subscriptions` + `/{id}` (own rows only).
  - Client: `/client/subscriptions` + `/{id}` (own rows only; rows carry no owner).
  - `roleScope.ts` maps role to endpoint base and player path; `api.ts` never calls an admin endpoint for reseller/client.
- `SubscriptionPicker` opens a modal with a search input and a 20-row paged list (Previous/Next, page/total); rows without a `playlistId` are disabled with `player.picker.noPlaylist`. Rows show owner (admin/reseller), plan and status.
- Selection rules:
  - Missing/invalid `subscriptionId`: the first playlist-capable row from the role's first picker page is auto-selected and written to the URL with `replace`; if none exists the page shows `player.noSubscriptions` while the picker remains usable.
  - A reseller/client `subscriptionId` whose detail is the neutral `404 subscription_not_found` falls back to their own first playlist-capable row (clearing category/stream); other detail failures (permission, server, network, non-neutral 404) show an alert with retry and leave the deep-linked stream untouched. An admin detail 404/403 shows the API refusal with retry.
  - Switching subscription clears `categoryId`/`streamId`, channel page and archive state, writes `subscriptionId`, and after the new first channels page loads auto-selects the first `hls_capable` channel (or the first channel when none is playable).
  - Selecting a category clears stream/page and auto-selects the first playable channel of that category's first page; clearing it returns to all channels. Selecting a channel writes `streamId` and starts no playback when `hls_capable` is false.
  - A deep-linked `streamId` is searched across `/player_api/{playlistId}/video_streams` pages (`limit=200`) until found. Found streams are selected even when unavailable; a missing stream keeps the channel list and shows `player.errors.streamNotFound` without starting playback or auto-selecting another channel. A lookup error shows `player.errors.streamLookupFailed` with retry.
  - The resolved stream is retained as a snapshot keyed by the derived playlist id and stream id, and is updated from the current page row or deep-search result. Channel paging keeps that snapshot while the next page is pending or lacks the stream, so Next/Previous never clears the selected stream, tears down Hls or starts a new `/live` preflight; the deep-link search runs only while the stream is initially unresolved (a snapshot disables it), so a stale lookup error cannot replace a playing stream. The snapshot is cleared only on an explicit subscription, category or stream change (or when its playlist/stream identity changes).
  - Subscription/category changes reset channel paging and archive UI state; channel paging is local state only and never in the URL.
  - A resolved subscription with no playlist id shows the explicit `player.noPlaylist` state in the stage, channel and EPG panes and disables the archive control with the same reason (a blocked subscription hint takes precedence over `selectChannel`).

### Player data and additive API fields

- `features/player/api.ts` reads only the public Player API via `apiGet` + React Query `AbortSignal`:
  - `GET /player_api/{playlistId}` base info (server name/host/port/timezone; subscription status, `allowed_output_formats`, tariff plan, connections).
  - `GET /player_api/{playlistId}/video_categories?page=1&limit=200` (bounded).
  - `GET /player_api/{playlistId}/video_streams` and `/video_streams/{categoryId}` with local `page` (page size 50; max API limit 200).
  - `GET /player_api/{playlistId}/epg/{streamId}` full EPG once per selection; current programme is computed locally from the loaded rows and a 30-second `useNow` clock tick (no `short_epg` call).
- The P5 additive video stream fields are consumed: `stream_type` (`permanent|ondemand|redirect|onlineseries|vodplaylist|fileplaylist`) and `hls_capable` (backend-authoritative: generated kind + effective HLS format). Playability is never inferred from source URLs or formats alone (`playability.ts`).
- Base-info `subscription.status` gates content queries: only `active`/`trial` load categories, streams, stream search and EPG. `expired`/`blocked` shows a localized inactive-subscription state and keeps the picker usable; base-info errors show a safe localized error with retry.
- `hooks/queries.ts` holds every read/write-free query hook keyed by role/playlist/page/filter/stream with signals passed through; no component fetches in a `useEffect`. The deep stream search loop lives inside its query function.

### Layout, EPG and current programme

- `PlayerScreen` is a titled `page-card`; its body starts with the subscription picker, status/plan tags and selected channel name, then a responsive CSS grid (`.player-grid` in `src/index.css`): left `ChannelList` (category selector with All + categories, scrollable channel buttons with logo/name + `Not playable` tag + pager), centre `VideoStage` (`<video controls playsInline>` + loading overlay + states + archive banner + current programme block), right `EpgPane` (full schedule) and `ArchivePanel`.
- Below the shell's 991px narrow breakpoint the grid collapses to one column; panes scroll internally without fixed viewport overflow; the page card compact toolbar rules remain in force.
- `epg.ts` provides pure helpers: `currentProgramme` (`start_date <= now < end_date` over absolute ISO instants), `orderProgrammes`, `isPastProgramme`, `isArchiveEligible`, `archivedProgrammes`, `resolveTimeZone` (IANA validation with browser-timezone fallback), `formatProgrammeTime`/`formatProgrammeRange` in the server's `server.timezone`.
- EPG rows show time range, title, description, a `Now` highlight for the current row and an archive play control for past eligible rows when archive is available. Empty/loading/error states are localized with retry on errors.

### HLS-first live playback

- Only `hls_capable === true` streams are played live. A stream with `hls_capable === false` stays listed and marked `Not playable` with a type-based localized reason: `OnDemand` -> `player.unavailable.ondemand`, `Redirect` -> `player.unavailable.redirect`, generated kinds without effective HLS -> `player.unavailable.noHls`, unknown -> `player.unavailable.generic`. Selecting one shows the unavailable state and never creates an Hls instance, calls `/live` or opens a connection row.
- Live source resolution (`VideoStage` effect):
  1. Dynamically import `hls.js`, check `Hls.isSupported()`; false -> `player.unsupported`, no request/Hls.
  2. Preflight `fetch(buildLiveHlsEntryUrl(playlistId, streamId), { method: 'GET', redirect: 'follow', cache: 'no-store', credentials: 'same-origin', signal })` with an `AbortController`. The entry is same-origin `/live/{encoded playlistId}/{encoded streamId}/hls` (no credential/token in the URL). P3b's internal 302 yields a sessionized final URL; `resolveSessionizedSource` requires `response.ok`, same origin, same path, a non-empty `session` query parameter and a final URL distinct from the entry. The preflight body is cancelled; only the final URL is kept.
  3. Create `new Hls({ enableWorker: true })`, attach the video, map fatal `ERROR` events (network/media/other) to safe locale keys, on `MANIFEST_PARSED` mark ready and call `video.play().catch(() => {})`, and `loadSource` the normalized source URL (`normalizePlaylistBaseUrl` appends a trailing slash before the session query so P3b's relative `seg_NNNNNN.ts?session=...` lines resolve under `/live/.../hls/`; the same ASP.NET route accepts the slash and the session is unchanged). Playlist reloads and segments reuse one HLS session/connection row.
- Cleanup on unmount/channel/subscription/category/archive switch/retry: abort preflight, destroy Hls, release/revoke any Blob URL, pause and clear the video source. Retry increments a nonce to rerun the effect. Safe errors never show raw URLs, server sentences or HLS details (`hls.ts` `playbackErrorKey`).

### Archive playback over P3c `/timeshift`

- Availability (`playability.ts` `archiveAvailability`): stream `has_archive` and `archive_days > 0`, base-info `allowed_output_formats` includes `ts`, and browser `Hls.isSupported()`. It is independent of live `hls_capable`: a TS-only Permanent stream cannot play live here but its archived TS can be wrapped and played; OnDemand/Redirect have no archive. Unavailable controls are disabled with `player.archive.noArchive` / `noTs` / `browser` / `checking`; precedence is blocked subscription (`subscriptionUnavailable`) -> no playlist (`player.noPlaylist`) -> no selected stream (`selectChannel`) -> stream-specific reason.
- Pure window logic (`archive.ts`): `MAX_ARCHIVE_WINDOW_MINUTES = 60`; durations offered 15/30/60; `programmeWindowDuration(programme, nowMs)` = ceil(programme length in minutes) clamped to 1..60 **and** capped by the whole minutes elapsed from the programme start at `nowMs`, so a just-ended fractional-minute programme yields a window that ends in the past instead of offering a button that fails validation (EPG eligibility also requires at least one whole archive minute elapsed); `validateArchiveWindow` requires a valid start, a whole duration 1..60, `start < now` and `start + duration <= now`; `clampArchiveDuration` clamps whole minutes to 1..60.
- URL builder `buildTimeshiftSegmentUrl(playlistId, streamId, startIso, durationMinutes, origin)` normalizes the start to UTC via `toISOString()` and builds `${origin}/timeshift/{encodeURIComponent(playlistId)}/{encodeURIComponent(streamId)}/{durationMinutes}/{encodeURIComponent(utcIso)}` (colons encoded as `%3A`, `Z` retained); it rejects a duration outside 1..60 or an invalid start. This matches the P3c strict route parser (`TimeshiftDateParser`: offset-aware ISO with optional fraction and `Z`, duration 1..10080, normalized to UTC).
- `buildArchiveManifest(segmentUrl, durationMinutes)` returns the exact one-segment VOD HLS manifest:
  ```
  #EXTM3U
  #EXT-X-VERSION:3
  #EXT-X-TARGETDURATION:<ceil(seconds)>
  #EXT-X-MEDIA-SEQUENCE:0
  #EXT-X-PLAYLIST-TYPE:VOD
  #EXTINF:<seconds.toFixed(3)>,
  <absolute timeshift segment URL>
  #EXT-X-ENDLIST
  ```
  `acquireArchiveBlob` creates one `blob:` URL (`application/vnd.apple.mpegurl`) and returns an idempotent lease; release revokes exactly once and a new window acquires a new lease.
- Flow: selecting "Play archive" on a past EPG row or a validated custom start + window stops/destroys live Hls (effect dependency change), builds the manifest Blob URL, attaches a fresh Hls instance and loads the Blob URL; hls.js fetches the manifest then the P3c TS segment URL (200/206/416 — P3c owns Range/coverage/404/416/TS delivery; the app never fetches or parses MPEG-TS itself). An archive selection carries its stream id (`activeArchiveSelection`); it is hidden in the stage whenever there is no stream, the subscription is blocked, or the selected stream differs, and a stale selection is cleared (rebuilding the archive form) when the selected stream identity changes or disappears. An archive banner shows `Playing archive: <programme>` (or `Playing archive` with no programme), start time and duration with "Back to live"; selecting another programme/time rebuilds the manifest and revokes the prior Blob URL; Back to live clears archive state and re-enters live playback (or the stream's unavailable state). Network/manifest errors in archive mode map to `player.archive.unavailable`; media/other errors map to `player.errors.playbackFailed`. Archive state is never stored in the URL; subscription/stream remain.
- P3c requires an active subscription and contiguous completed archive coverage; failures render safe localized errors, never raw paths or exception text.

### "Open player" actions on streams tables

- Admin `/admin/video-streams`: the old disabled Play stub in the same row-action slot is now the active `Open player` action (`PlayCircleOutlined`, `videoStreams.actions.openPlayer`). It is enabled only for `Running` rows and navigates to `/admin/player?streamId={encodeURIComponent(stream.id)}`. `Stopped` rows keep the slot disabled with the `hinted` reason `videoStreams.actions.openPlayerStopped`. The action count stays five, `actionsColumnWidth(5)` / widths `40,100,70,262,170,180,150,90,168` / total 1230 are unchanged.
- Reseller `/reseller/video-streams` and client `/client/video-streams`: a toolbar `Open player` button (`PlayCircleOutlined`, `player.open`) sits in the existing card `extra` after the width reset and navigates to `/reseller/player` or `/client/player` via the navigation menu path. No columns, widths (1190 total), selection or row actions change; no other table gets the button.
- No admin page exposes a toolbar player button; the admin row action is its product button.

### i18n, probes, tests and screenshots

- All new keys live in both `src/locales/en.ts` and `ru.ts` (`nav.items.player`, `player.*`, `videoStreams.actions.openPlayer/openPlayerStopped`), type-checked by `Translation` and `probe:i18n`.
- Unit tests under `tests/features/player/` cover playability/reasons/archive availability, live URL/session validation/error mapping, archive duration/validation/URL encoding/manifest text/Blob lease lifecycle/stream-bound selection/just-ended programme clamping, EPG current boundaries/timezone/archived list, URL state parse/normalize/clear/auto-selection/deep-search page count and uppercase UUID canonicalisation, stream-selection snapshot retention across paging/deep-link gating, neutral subscription-detail error classification, role endpoint mapping and picker row mapping.
- `probe:render` adds: player route resolution inside each guarded area, rail `player` immediately after `dashboard` for all three roles, loading-state renders of all three pages asserting `page-card`, visible `Online player` title, picker, channel pane, stage/video, EPG pane and archive panel, player locale keys in both bundles, uppercase UUID URL canonicalisation, type-only hls.js import + single playback-effect dynamic import, the admin streams Open player action (seeded Running enabled / Stopped disabled, five buttons per row, unchanged widths/totals), and the reseller/client video-streams toolbar Open player buttons with unchanged table totals. Existing table width/action invariants remain.
- `probe:paths` reports `/player_api` as a used proxied prefix (the audit's first-segment parser now accepts underscores); `/live`/`/timeshift` remain proxied/allowlisted. No proxy prefix was added.
- Runtime checks use Playwright against the Vite dev server and compose Postgres/Redis + API with throwaway accounts per `docs/probes.md`; screenshots live under `.tmp-runtime/` and are not committed. Real decoded live/archive media is claimed only when a real HLS/TS fixture or FFmpeg 9.1 is available; otherwise the report states UI/URL/manifest/request verification and real-media `not_run`.

### Files

- `src/features/player/`: `api.ts`, `roleScope.ts`, `playability.ts`, `hls.ts`, `archive.ts`, `epg.ts`, `urlState.ts`, `streamSelection.ts`, `errors.ts`, `subscriptionPicker.ts`, `types/*`, `hooks/{queries,useNow}.ts`, `components/{PlayerScreen,SubscriptionPicker,ChannelList,VideoStage,EpgPane,ArchivePanel}.tsx`.
- `src/pages/{admin,reseller,client}/PlayerPage.tsx`; `src/utils/navigation.ts`; `src/pages/admin/VideoStreamsPage.tsx`; `src/pages/{reseller,client}/content/VideoStreamsPage.tsx`; `src/locales/{en,ru}.ts`; `src/index.css` (`.player-*`); `vite.config.js` (`vendor-hls` lazy chunk); `scripts/probe-render.jsx`; `scripts/api-paths-audit.mjs` (underscore prefix); `tests/features/player/*`.
