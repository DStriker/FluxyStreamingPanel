> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## The reseller content API: read-only, source-free catalogue access

The reseller panel's **Контент** area reads the installation's content catalogue without exposing
playback paths, credentials or operator-only configuration. Every route is under `/reseller/`,
gated by the reseller role alone, read-only by route absence (explicit `405` fences) and marked
`Cache-Control: no-store` on every read.

| Endpoint | Query | Answer |
| --- | --- | --- |
| `GET /reseller/video-streams` | `page`, `pageSize`, `search`, `categoryId`, `status`, `type`, `sortBy` (`name` \| `category` \| `status` \| `type`, default `name`), `sortOrder` (`asc` \| `desc`, default `asc`) | `{ items: [{ id, name, status, type, categoryId, categoryName, logoUrl, hasEpg }], total, page, pageSize }`, `no-store` |
| `GET /reseller/audio-streams` | same query and defaults | `{ items: [{ id, name, status, type, categoryId, categoryName, logoUrl }], total, page, pageSize }`, `no-store` |
| `GET /reseller/video-on-demand` | `page`, `pageSize`, `search`, `categoryId`, `status`, `type`, `sortBy` (`name` \| `category` \| `status` \| `type` \| `releaseDate` \| `rating`, default `name`), `sortOrder` | `{ items: [{ id, name, status, type, categoryId, categoryName, posterUrl, releaseDate, rating }], total, page, pageSize }`, `no-store` |
| `GET /reseller/series` | `page`, `pageSize`, `search`, `categoryId`, `status`, `sortBy` (`name` \| `category` \| `status` \| `releaseDate` \| `rating` \| `seasons` \| `episodes`, default `name`), `sortOrder` | `{ items: [{ id, name, status, categoryId, categoryName, posterUrl, seasonsCount, episodesCount, releaseDate, rating }], total, page, pageSize }`, `no-store` |
| `GET /reseller/series/{id}` | — | the same safe series row, or `404 series_not_found`; `no-store` |
| `GET /reseller/series/{seriesId}/episodes` | `page`, `pageSize`, `search` (display name only), `seasonNumber` (`1`..`999`), `status`, `type`, `sortBy` (`season` \| `episode` \| `name` \| `status` \| `type` \| `releaseDate` \| `rating`, default `season`), `sortOrder` | `{ items: [{ id, seriesId, seasonNumber, episodeNumber, name, status, type, releaseDate, rating }], total, page, pageSize }`, `no-store` |
| `GET /reseller/bouquets` | — (unpaged, ordered by bouquet position) | `{ items: [{ id, name, sortOrder, videoStreamCount, audioStreamCount, videoOnDemandCount, seriesCount }] }`, `no-store` |
| `GET /reseller/bouquets/{id}/content` | `contentType` required (`videostream` \| `audiostream` \| `videoondemand` \| `series`) | `{ members: [{ id, name, categoryId, categoryName }] }` only, or `404 bouquet_not_found`; `no-store` |
| `GET /reseller/content-categories` | `type` required (same four values) | `{ items: [{ id, name, contentType, sortOrder }] }` (unpaged), `no-store` |

The five paged lists use the same bounds as their admin counterparts: `page` is one-based,
`pageSize` defaults to `20` and is at most `1000`, and `search` is at most `200` characters.
Broken values are refused rather than clamped and are keyed by their camelCase query parameter name
(`page`, `pageSize`, `search`, `categoryId`, `status`, `type`, `sortBy`, `sortOrder`,
`seasonNumber`, `contentType`) with `400 validation_failed`. Status, type and sort parsers are the
admin text parsers, applied case-insensitively after trimming; the lowercase content type parser is
`ContentTypeTextParser` in `Controllers/Support/`. The responses carry the admin enum member spelling
for `status`, `type` and `contentType`, and `yyyy-MM-dd` for release dates.

| Case | Answer |
| --- | --- |
| No valid token | `401 auth_required` through the shared `{ code, message }` envelope |
| A client or admin session | `403 auth_role_changed` |
| The token has no subject | `401 auth_required` through `ApiResults.Anonymous()` |
| A broken query parameter | `400 validation_failed`, keyed by the camelCase field name |
| Missing/invalid `type` on categories, `contentType` on bouquet content | `400 validation_failed`, keyed `type` / `contentType` before any database read |
| Missing series on detail or episodes | `404 series_not_found`; the episodes action checks the series **before** validating the query |
| Missing bouquet on content (valid `contentType`) | `404 bouquet_not_found`; `contentType` is validated **before** bouquet existence |
| Any read-only fence (below) | `405 method_not_allowed` through a `MessageResponse`, with no CSRF check, no body/identifier read and no database work |
| Unrelated unknown path | normal `404 not_found` from the status-page envelope |

### The gate is the role alone, no permission and no new dependency

All seven content controllers carry
`[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]` at class level, with **no permission
attribute** on the class or any action. This is the same rule as every other `reseller/*` controller:
the base `Reseller` group holds no permissions because `UserPermissionCatalog` assigns every member
to `Admin`, so a stacked permission would deny the screen to its only legitimate caller. These
routes are **global content reads**, not reseller-owned rows: they take no reseller or owner
identifier and no query parameter can widen or narrow them outside the catalogue's own filters.

There is no new `UserPermission` member, no catalog change, no migration and no npm/NuGet dependency;
existing admin behavior is unchanged.

### Read-only by route absence; explicit GET-only fences

No write route exists on the reseller surface. Each controller declares its reads with `HttpGet`
only and answers the admin write/bulk/import/transcode/state-transition paths with explicit
`AcceptVerbs` fence actions returning `405` and the standard
`{ code: "method_not_allowed", message }` body. Fence actions take no body, no identifier parameter
and inject no database service; they require no CSRF token. Declared GET routes win over fences.

| Resource | Fences (405) |
| --- | --- |
| `reseller/video-streams` | collection non-GET; `bulk`, `import`, `{id}` and `{id}/start\|stop\|restart` all verbs |
| `reseller/audio-streams` | collection non-GET; `bulk`, `import`, `{id}` and `{id}/start\|stop\|restart` all verbs |
| `reseller/video-on-demand` | collection non-GET; `bulk`, `import`, `transcode-formats`, `{id}`, `{id}/play` and `{id}/transcodes` all verbs |
| `reseller/series` | collection non-GET; `{id}` non-GET (`GET` is the safe detail); `bulk`, `transcode-formats` and `{id}/seasons` all verbs |
| `reseller/series/{seriesId}/episodes` | collection non-GET; `bulk`, `{episodeId}` and `{episodeId}/transcodes` all verbs |
| `reseller/bouquets` | collection non-GET; `order`, `{id}` all verbs; `{id}/content` non-GET (`GET` is the members read) |
| `reseller/content-categories` | collection non-GET; `order` and `{id}` all verbs |

`{id}`, `{seriesId}` and `{episodeId}` fences are declared with the `:guid` constraint like their
admin counterparts, so a non-guid or unrelated sub-path stays a normal `404` instead of becoming a
catch-all `405`.

### Source-free allowlists and deliberately forbidden fields

Every response contract is a safe projection in `Fluxy.API/Contracts/ResellerContent/`, one type per
file. The exact allowlists are the table above. Never serialized on this surface:

- stream and VOD sources: `activeSource`, `sources`, `files`, `source`, `restreamUserAgent`,
  `restreamProxy`, `restreamCookies`, `restreamHeaders`, transcoding/server/archive references;
- programme guide internals: `epgSourceId`, `epgChannelKey` (only the derived `hasEpg` boolean is
  answered for video streams, and audio streams have no EPG field at all);
- VOD/episode delivery and metadata: `subtitleUrl`, `playUrl`/`playbackUrl`, `imageUrl` on episodes,
  `imdbId`, `backdropUrl`, `plot`, `cast`, `director`, `genres`, `countryCode`;
- series configuration: transcoding profile, bouquet ids and the full admin detail shape;
- bouquet content: `available` is never answered – only `members` is returned;
- episode rows contain neither `source` nor `imageUrl`.

`hasEpg` follows the one shared rule, `VideoStreamEpg.Configured(EpgSourceId, EpgChannelKey)`: a
guide source id must be present **and** the channel key must be non-blank. A key without a source, a
source without a key and a whitespace-only key all answer `false`.

### Dedicated source-free reseller episode path and name-only search

The admin `IEpisodeService.GetPageAsync` keeps its existing behaviour unchanged (search matches the
episode name **or** source, and the row includes the source and image address). The reseller surface
uses a dedicated path instead:

- `Fluxy.Core/Series/ReadModels/ResellerEpisodeListItem` and `ResellerEpisodePage` carry only the
  safe episode columns;
- `Fluxy.Core/Series/Interfaces/IResellerEpisodeService` delegates to
  `IEpisodeRepository.GetResellerPageAsync`;
- `Fluxy.Application/Series/Services/ResellerEpisodeService` is registered scoped in
  `AddApplicationServices`;
- `EpisodeRepository.GetResellerPageAsync` uses the same series scoping, filters, paging, sorting and
  tie-breaks as the admin read, but its search predicate is name-only
  (`Name != null && Name.ToLower().Contains(needle)`) and its SQL projection selects no source or
  image address.

The integration suite proves the oracle: a reseller searching a source substring gets `0` rows,
while the admin search still matches the same substring and includes `source`.

### Bouquets answer members only

`GET /reseller/bouquets/{id}/content` reuses `IBouquetService.GetContentAsync` (so bouquet-existence
and content-kind rules stay in one place) and projects only `content.Members`. The admin response's
`available` catalogue-wide list is omitted, so a reseller cannot enumerate every content item of the
installation through one bouquet read.

## Layering

| Layer | Files |
| --- | --- |
| Core read models/interfaces | `Fluxy.Core/Series/ReadModels/ResellerEpisode*.cs`, `Fluxy.Core/Series/Interfaces/IResellerEpisodeService.cs`, `Fluxy.Core/Series/Repositories/IEpisodeRepository.cs` (`GetResellerPageAsync`) |
| Application | `Fluxy.Application/Series/Services/ResellerEpisodeService.cs`, `Fluxy.Application/ServiceCollectionExtensions.cs` registration |
| DataAccess | `Fluxy.DataAccess/Repositories/EpisodeRepository.cs` (`GetResellerPageAsync` + safe projection) |
| API contracts | `Fluxy.API/Contracts/ResellerContent/*` (one type per file) |
| API support | `Fluxy.API/Controllers/Support/ContentTypeTextParser.cs` |
| API controllers | `Fluxy.API/Controllers/Reseller/Reseller{VideoStreams,AudioStreams,VideoOnDemand,Series,SeriesEpisodes,Bouquets,ContentCategories}Controller.cs` |
| Integration tests | `tests/Fluxy.IntegrationTests/Reseller/ResellerContentTests.cs` |

## Verified by running

`dotnet build FluxyBackend.slnx -c Release` clean. The `ResellerContentTests` integration suite drives
the real pipeline and checks the role gate (`401 auth_required` anonymous, `403 auth_role_changed`
for client/admin, `200` for reseller on every declared read, and admin routes still refusing a
reseller), `Cache-Control: no-store` on every read, paging/filter/sort parity and camelCase-keyed
`400 validation_failed` refusals, exact response key allowlists with seeded sentinel values and
forbidden key checks, the `hasEpg` rule on video streams and no EPG on audio, the name-only reseller
episode search versus the unchanged admin source search, members-only bouquet content, missing
series/bouquet `404`s with the documented check order, the full `405 method_not_allowed` fence matrix
with malformed bodies and no CSRF and no row/state mutation, and normal `404`s for unrelated paths.
`dotnet ef migrations has-pending-model-changes --project Fluxy.DataAccess` reports no pending model
changes.
