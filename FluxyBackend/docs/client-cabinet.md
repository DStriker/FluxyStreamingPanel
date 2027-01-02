# Client cabinet - reads (Increment 1) and self-service controls (Increment 2 + follow-up)

> Back to [AGENTS.md](../AGENTS.md).

## Scope and gate

`Fluxy.API/Controllers/Client/` implements the client cabinet: the dashboard, the caller's own
subscriptions with bounded self-service edits, the preferred-server picker, the tariff plans
available to the caller's account group, the caller's own connection logs and the active content
catalogue. Every controller carries the existing `ClientOnly` policy
(`AuthenticationExtensions.ClientPolicy`): anonymous callers get `401 auth_required`, another
role gets `403 auth_role_changed`; no new permission member, catalog change, migration, dependency,
audit row or reseller/admin DTO was added.

Ownership is always the token subject: `Subscription.UserId == sub`, never a query-supplied
owner/creator/group or `ResellerId`. A foreign or missing subscription answers the same
`404 subscription_not_found`; a connection-log query naming a foreign or missing
`subscriptionId` answers an empty page with `total: 0`. Every read is `Cache-Control: no-store`
and GET-only. The subscription writes are `PATCH /client/subscriptions/{id}`, the
`POST /client/subscriptions/playlist-id` mint (which writes nothing) and the
`POST /client/subscriptions/{id}/reset-connections` reset-all; every other write,
collection method, bulk/prolong path and per-row non-PATCH method is an explicit
`405 method_not_allowed` fence that reads no body or identifier and requires no CSRF.

## Endpoints

| Route | Purpose |
| --- | --- |
| `GET /client/dashboard` | usable/total subscriptions, active connections, nearest expiry, up to eight usable subscription previews and five recent connections |
| `GET /client/subscriptions` | own subscriptions, server-paged; `search` (playlist/MAC), `status`, `sortBy=createdAt|expireAt`, `sortOrder` |
| `GET /client/subscriptions/{id}` | own subscription: plan name, expiry, state, present service identifiers, allowlists, preferred server id/name, enforced `isIspLock` and server-authoritative `identifierEditing` capability |
| `PATCH /client/subscriptions/{id}` | replace an existing editable service identifier, edit the two allowlists, set/clear the preferred server and toggle `isIspLock`; eight-field exact allowlist |
| `POST /client/subscriptions/playlist-id` | mint a fresh unused 32-lowercase-hex playlist id for the settings screen; writes no subscription |
| `POST /client/subscriptions/{id}/reset-connections` | CSRF; role-only ownership `UserId == subject`; cancels in-process relays and stamps `ended_at` on every live connection row of the own subscription; `200 { code: "connections_reset", message, resetCount }`, `404 subscription_not_found` for foreign/missing, no-store; idempotent |
| `GET /client/servers/options` | bare `[{ id, name }]` preferred-server picker ordered by name; no admin-only fields |
| `GET /client/tariff-plans` | plans available to the caller's group; `search`, `sortBy=name` only, server-paged |
| `GET /client/connection-logs` | own connection log for the requested `kind` (`video` \| `audio` \| `vod` \| `series` \| `timeshift`); `state`, `search`, `subscriptionId`, `ip`, `country`, `isp`, `userAgent`, inclusive `startedFrom`/`startedTo`, `sortBy=startedAt|endedAt` |
| `GET /client/video-streams` | active video streams, four-field catalogue, `search`, `sortBy=name|category` |
| `GET /client/audio-streams` | active audio streams, same four-field catalogue |
| `GET /client/video-on-demand` | active on-demand items, four-field catalogue |
| `GET /client/series` | active series, four-field catalogue plus episodes child |
| `GET /client/series/{id}` | one active series (parent detail for the episodes page; missing/inactive = `404 series_not_found`) |
| `GET /client/series/{seriesId}/episodes` | active episodes of one active series, name-only search, `sortBy=season|episode|name` |
| `GET /client/bouquets` | all bouquets, unpaged, active-only counts |

## Field allowlists

All client contracts live in `Fluxy.API/Contracts/ClientDashboard/`, `ClientSubscriptions/`,
`ClientServers/` and `ClientContent/`. The subscriptions **list** and dashboard contracts are exact
allowlists that exclude owner/issuer/group fields, raw identifiers beyond the row's own id, plan
cost, trial/duration/stored values, secrets, locks, preferred-server fields, bouquets on
subscriptions, broadcast/stream/server ids, credits and audit timestamps. The subscriptions
**list** item additionally carries the additive effective capability projection the client
subscription list's read-only playlist service strip reads for the playlist download button:
`hasPlan`,
`supportsPlaylist`, `supportsMag`, `supportsEnigma2` and `outputFormats` (effective plan formats
or, plan-less, the stored ones), matching the admin list's effective semantics. The **detail**
contract adds only the preferred server id/name and the `isIspLock` flag beside the existing
identifiers, allowlists and `identifierEditing`; `isCountryLock`, `isStbLock`, plan identity, cost,
bouquets, output formats and audit timestamps remain excluded there; the details card has no
download control (the button lives only on the client list's read-only playlist service strip next to its id). The client server
picker is its own minimal `{ id, name }` contract and
never exposes timeshift-only, latency, address, port, status, credentials or internal server flags.

The client **tariff-plan** contract (`ClientTariffPlanItemResponse`) intentionally includes
`id, name, isTrial, durationValue, durationUnit, supportsM3u, supportsMag, supportsEnigma2,
outputMpegTs, outputHls, maxConnections, bouquetNames`; it excludes cost, user-group identifiers
and counts, strict STB, restream, multiple-country flags, timestamps and bouquet identifiers.

The client content catalogue is active-only and minimal: video/audio carry
`id, name, logoUrl, categoryName`; on-demand and series carry `id, name, posterUrl, categoryName`;
episodes carry `id, seasonNumber, episodeNumber, name`; bouquets carry `id, name` and the four
active counts. No status, type, active source, sources, EPG/hasEpg, server/transcoding/archive
reference, release date, rating, season/episode count, playback/image address beyond logo/poster,
category filter or content-categories route exists. Search is name-only; the series episode read
uses `IEpisodeRepository.GetClientPageAsync`. Bouquets have no content child and `/client/content`
is not a route.

The dashboard's `subscriptions[].services` lists the identifiers actually present on the row
(`playlist`, `mag`, `enigma2`), derived by the shared `ClientSubscriptionRules`, not the plan's
support flags.

## Increment 2 and follow-up: client self-service controls

`AdminBlacklistEntryResponse` gains additive `expiresAt` and `isAuto` fields for temporary bans; the
admin screen shows the expiry/auto marker while manual delete stays available. Expiry and auto
state are not editable through the API.

`GET /client/subscriptions/{id}` adds `identifierEditing`, `preferredServerId`,
`preferredServerName` and `isIspLock`:

```
identifierEditing:
  playlist: { editable, reason }
  mag:      { editable, reason }
  enigma2:  { editable, reason }
```

Each capability is derived server-side by `ClientSubscriptionRules.IdentifierCapability` from the
attached plan's `SupportsM3u` / `SupportsMag` / `SupportsEnigma2`, whether a plan is actually
attached, and whether the row currently carries that service. Reasons are checked in this order:
`service_absent` (service not present, so adding is never allowed), `plan_missing` (no attached and
resolved plan), `plan_not_supported` (plan flag off), otherwise `editable` with `editable: true`.
The stored subscription list's plan-less effective flags are never used as capability.

`PATCH /client/subscriptions/{id}` accepts only the exact, case-sensitive top-level JSON properties
`playlistId`, `magMac`, `enigma2Mac`, `ipWhitelist`, `userAgentWhitelist`, `preferredServerId`,
`clearPreferredServer` and `isIspLock`. The action receives the raw `JsonElement` and parses its
top-level properties after CSRF and ownership checks, so every other property - `tariffPlanId`,
`tariffPlan`, `plan`, `expireAt`, `maxConnections`, `outputFormats`, `bouquetIds`,
`isRestreamer`, `isStbLock`, `isCountryLock`, `isTrial`, `resellerId`, `ownerId`,
`ownerUsername`, `preferredServerName`, `status`, `createdAt`, `updatedAt`, `playToken`,
`derived`, `credits`, every unknown name, every PascalCase/uppercase case variant (including
`PlaylistId`/`PLAYLISTID`, `PreferredServerId`, `ClearPreferredServer`, `IsIspLock`), every
null-valued forbidden property and every exact duplicate allowed key - is refused
`400 validation_failed` by canonical camelCase name collision-safely (case variants collapse to
one key, never a 500), with no partial write.

- **Identifiers are replacements only.** A non-null non-blank value is validated and canonicalized
  with `SubscriptionRules.ReadPlaylistId` (32 lowercase hex) or `ReadMac` (uppercase colon-separated
  `XX:XX:XX:XX:XX:XX`) only when the capability is `editable`. A blank/empty value is refused
  keyed by its field; null/absent keeps; there is no add, clear or service add/remove. The playlist
  id is generated through the mint endpoint below and never typed into a free-form field in the UI;
  the PATCH still validates a valid 32-lowercase-hex value exactly as admin/reseller do. Same value
  is a `200 subscription_updated` no-op without touching `updated_at`.
- **Preferred server** mirrors the admin/reseller set/clear vocabulary: `preferredServerId` names
  an existing server (a valid uuid naming no server is `400 validation_failed` keyed
  `preferredServerId`; malformed uuid or wrong JSON type is refused under the same key);
  `clearPreferredServer: true` nulls the reference; absent, JSON null, blank `preferredServerId`
  and a false/null clear flag keep. A request that both names a preferred server and sets
  `clearPreferredServer: true` is refused `400 validation_failed` keyed `clearPreferredServer`
  (the client rule is stricter than admin/reseller, where an id wins over the flag). Both reach
  every own row regardless of plan, and changing the server moves only `updated_at`.
- **Provider lock (`isIspLock`)** is the admin-parity stored flag, accepted only as a strict JSON
  boolean (`true`/`false`; a string, number or null is `400 validation_failed` keyed `isIspLock`;
  absent keeps). It has no plan counterpart, so the admin form never disables it by plan and
  neither does the client surface, including plan-less rows. It is **enforced** by the shared
  public-API guard: the subscription is pinned to the provider resolved on its first successful
  public request (`pinned_isp`), and later requests from another provider are refused with
  `isp_restricted`; disabling it clears the pin and re-enabling pins again on the next valid
  request. The effective country lock comes from the attached plan (`!AllowMultipleCountries`) or
  the stored flag and uses the same first-resolved `pinned_country_code` semantics; the effective
  STB lock is computed from plan `StrictStbDeviceId` or the stored flag but is **deferred to P4**
  (the MAG portal owns the STB device-id). `isCountryLock` and `isStbLock` remain forbidden on the
  client PATCH. `UserAgentWhitelist` is enforced as a case-insensitive full-string match and
  `IpWhitelist` as exact/CIDR IPv4/IPv6; all flag denials are neutral 404s and never open a
  throttle window.
- **Playlist-id mint** is `POST /client/subscriptions/playlist-id`: ClientOnly, CSRF required
  (`400 csrf_invalid`), no-store, answered `200 { playlistId }` with a fresh unused 32-character
  lowercase-hex value from the same `ISubscriptionService.GeneratePlaylistIdAsync` generator as
  admin/reseller. It writes no subscription. `GET`/`PUT`/`PATCH`/`DELETE` on that address are
  `405 method_not_allowed`; it does not collide with `{id:guid}` routes.
- **Preferred-server picker** is `GET /client/servers/options`: ClientOnly, no permission, no-store,
  a bare array of `{ id, name }` ordered by name from `IServerService.GetOptionsAsync`, with no
  query parameters and no admin-only fields (no timeshift-only, latency, address, port, status,
  credentials or internal flags). Write methods on the collection/options and every method on a
  per-server path are `405 method_not_allowed`.
- **Duplicates** across any subscriptions return `409 subscription_already_exists` keyed by
  `playlistId`/`magMac`/`enigma2Mac`; the unique-index race maps to the same answer. No row is
  overwritten.
- **Allowlists** follow the existing `SubscriptionRules.NormalizeIpWhitelist` and
  `NormalizeUserAgentWhitelist` validation/limits (max 20 entries, 200-char UA): null/absent keeps,
  `[]` clears, non-empty replaces wholesale; invalid values are `400 validation_failed` keyed by
  `ipWhitelist`/`userAgentWhitelist`. They are editable on any own subscription, including
  plan-less and unsupported-plan rows.
- **Order and refusals.** CSRF is checked first (`400 csrf_invalid` before ownership/body),
  then the owned row is read (foreign/missing = `404 subscription_not_found` before any field
  rule), then forbidden fields and body values are judged (`400 validation_failed`); duplicates
  are `409`; the order above is re-checked by the service on every write, not trusted from the UI.
  There is no status gate: own Expired/Trial rows remain editable; Blocked owners cannot
  authenticate. An unchanged patch (including preferred server and `isIspLock`) is a no-op; a
  changed patch persists through one `IUnitOfWork.SaveChangesAsync`, moving only `updated_at` with
  no audit rows.
- **Responses.** Every PATCH and mint answer, including success, sets `Cache-Control: no-store`.
  Success and refusals use the established `{ code, message }` envelope (with `errors` only when
  fields were rejected); forbidden subscription fields never leak.

## Reuse and storage

The dashboard composes from shared repositories/reads; the client subscriptions service reuses
`SubscriptionRules`/`ClientSubscriptionRules`, probes `IServerRepository.GetReferenceAsync` for a
named preferred server and delegates playlist minting to `ISubscriptionService`; the content reads
reuse the neutral content services with forced active predicates and map into the client contracts. Dedicated DataAccess
paths exist only for active series detail, the active-only client episode page, active-only
bouquet counts and owner-scoped dashboard connection reads. Request paging and counts run under
the same predicate in SQL; no per-account cache exists.

`/client` is the third SPA/API prefix on one origin and must be split on `Accept` in production
exactly like `/admin` and `/reseller` (see [http-pipeline.md](http-pipeline.md) and
[reseller-dashboard.md](reseller-dashboard.md) D9). The frontend half is the client cabinet under
`FluxyFrontend/src/pages/client/` and `FluxyFrontend/docs/api-same-origin.md`.

The frontend draws the dashboard (home heading "Главная"/"Home"), subscriptions list (with the
read-only playlist service strip carrying the playlist id and «Скачать плейлист» button next to
it, no separate Playlist column), settings
page (read-only facts plus generated-playlist, bounded MAC replacement, allowlists, preferred
server and provider-lock blocks with first-resolved enforcement hint), tariff plans, both connection-log modes, the five active
content pages and the series episodes child. The settings page has no free-form playlist input:
"Сгенерировать"/"Generate" calls the client mint endpoint and confirms old/new ids before PATCHing
the generated value. The client server picker queries `GET /client/servers/options` through
`useClientServerOptions`. The client mutations are exactly `useUpdateClientSubscription` (the
eight-field PATCH) and `useGenerateClientPlaylistId` (the mint POST); country/STB locks, plan/
owner/expiry/max/format/bouquet edits, bulk, prolong and delete do not exist. `isIspLock` is
now enforced by the public-API guard with first-resolved provider semantics; `isCountryLock` and
`isStbLock` stay forbidden on the client PATCH (the effective STB lock is computed and recorded in
P0, enforced in P4 with the MAG portal).


## P4 note

`Subscription.StbDeviceId` is admin-API-only in P4. The client cabinet contract (including
`PATCH /client/subscriptions/{id}` and its forbidden-field refusals) is unchanged and never
exposes `stbDeviceId`.
