> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## The video-on-demand API: `admin/video-on-demand`

The on-demand catalogue, built as its own domain (`Fluxy.Core/Vod`, `Fluxy.Application/Vod`) rather than a third kind of stream. A video on demand has one address and a body of metadata a live stream has no place for, and its screen answers a different question: not "what is broadcasting" but "what is published, and can I play or convert it".

| Endpoint | Auth | Answer |
| --- | --- | --- |
| `GET /admin/video-on-demand` | `Permission.ViewVideoOnDemand` | page: `page`, `pageSize`, `search`, `categoryId`, `status`, `type`, `sortBy`, `sortOrder` |
| `GET /admin/video-on-demand/{id}` | View | one video with its media and metadata; `404 video_on_demand_not_found` |
| `POST /admin/video-on-demand` | CSRF + `Permission.EditVideoOnDemand` | `201 video_on_demand_created` + relative `Location` |
| `PATCH /admin/video-on-demand/{id}` | CSRF + Edit | `200 video_on_demand_updated` |
| `DELETE /admin/video-on-demand/{id}` | CSRF + Edit | `200 video_on_demand_deleted`, `404` on a second |
| `POST /admin/video-on-demand/bulk` | CSRF + Edit | `200 video_on_demand_bulk_completed`, one entry per identifier |
| `POST /admin/video-on-demand/import` | CSRF + Edit | `200 video_on_demand_import_completed`, counts and per-line problems |
| `GET /admin/video-on-demand/{id}/play` | View | `302` for a redirect, the bytes for a relay |
| `GET /admin/video-on-demand/transcode-formats` | View | `{ available, formats, job? }` |
| `GET /admin/video-on-demand/{id}/transcodes` | View | `{ available, formats, job? }` |
| `POST /admin/video-on-demand/{id}/transcodes` | CSRF + Edit | `202 transcode_started` / `409 transcode_in_progress` / `503 transcode_not_configured` / `400` / `404` |

- **`VodType` is two answers to "who carries the bytes".** `Relay` is served by this installation: a local path through `PhysicalFile` with range processing, or an absolute `http(s)` address streamed through the API with the `Range` header forwarded. `Redirect` answers `302` to the source and lets the browser fetch it. A redirect whose source is a local path, and a relay whose source is neither a URL nor a readable file, answer `409 video_on_demand_not_playable` rather than inventing a destination. The list response deliberately omits the source: the play button uses the endpoint, so a page of twenty rows does not carry twenty long paths.
- **The status is a row fact, not a process fact.** `Active`/`Inactive` controls what clients are offered; the play endpoint serves an inactive item too, because an operator previewing a file before publishing it is exactly who it serves. There is no start/stop action.
- **The metadata is a body of optional fields**, not a second resource: `imdbId`, `posterUrl`, `backdropUrl`, `plot`, `cast`, `director`, `genres`, `releaseDate`, `rating` and `countryCode`. `cast` and `genres` are PostgreSQL `text[]` columns because they are read with the row and never queried by position; a child table would buy a join and the "unloaded collection reads as empty" bug for an order the array already keeps. The date is a `date` (no time of day); the rating is `numeric(3,1)` validated to 0–10 with one decimal; the country is an upper-case ISO alpha-2, validated against the same runtime regions the login guard uses (the catalog now lives in `Core/GeoIp/Utils/CountryCodes.cs`).
- **A name is unique within its category** (`UNIQUE(category_id, name)`, index `IX_vod_items_category_id_name`), compared case sensitively like every other name here. A lost race is mapped to `409 video_on_demand_already_exists` only when that exact index was the one refused; any other unique violation is rethrown.
- **PATCH keeps and clears without a second field.** An absent text property keeps, an empty string clears; `cast`/`genres` follow the list rule (absent keeps, `[]` clears, a list replaces). `releaseDate` and `rating` travel as **text** on PATCH so that "keep" and "clear" are distinguishable; the create endpoint takes the date as text and the rating as a number. The form converts the rating to text only on the update call.
- **The list is paged, filtered and sorted server side**, for the same `total` reason every other table here is. Sort fields: `name`, `category`, `status`, `type`, `releaseDate`, `rating`; the two nullable ones group their nulls last in both directions. The response includes the category name and omits the source and metadata; the detail endpoint carries the rest.
- **Bulk operations are the single-row writes applied in a loop**: `change-status`, `move-category`, `change-type` and `delete`. A move that collides with a name already used in the destination refuses that row alone and the others still move.
- **The import reuses the M3U reader the streams use** (`M3uPlaylistParser`, with the on-demand entry limit passed explicitly). Each entry becomes one video: the title names it, its address is the source, `tvg-logo` is the poster when it fits. A name already in the category or repeated in the file is **skipped**; a line that cannot become a video is **failed**; the counts add up to `total`. One save writes the batch, and a name taken between the check and the save is `409 video_on_demand_import_conflict` with nothing written.
- **Transcoding is real in P3b (FFmpeg 9.1).** `GET /admin/video-on-demand/transcode-formats` and
  `GET /{id}/transcodes` answer `{ available, formats, job? }` where `available` is true iff FFmpeg
  9.1 probes successfully and `job` is the latest in-memory snapshot
  `{ state: "running"|"succeeded"|"failed", format, startedAt, finishedAt?, errorCode?, message? }`
  (no job table/row). `POST /{id}/transcodes` keeps CSRF -> existence -> format order and answers
  `202 transcode_started` for a new job, `409 transcode_in_progress` while that item already has a
  running job, `503 transcode_not_configured` only when FFmpeg is unavailable, `400 validation_failed`
  for an invalid format and `404` for a missing item. The job reloads the item's
  `TranscodingProfileId`, acquires an http/https source (bounded manual redirects, 200 only, 10s
  headers timeout, downloaded to temp) or an existing local file (never overwritten/deleted), runs
  ffmpeg with the container muxer to a per-run temp directory, moves the output under
  `{OutputRoot}/transcodes/vod/{vodId}/{runId}.<ext>`, then atomically switches `Source` and
  `Type=Relay` only when the item's source and profile are unchanged (`source_changed` otherwise; the
  new output is deleted and the row untouched). A prior source is deleted only when it is a managed
  output under that item's transcode directory; the original source is never deleted. Failures expose
  safe `source_unavailable`/`transcode_failed`/`source_changed`/`ffmpeg_unavailable`/`cancelled`
  codes and generic sentences with no URL/path/stderr/exception text; temp directories are cleaned;
  jobs are cancelled/killed on shutdown. See [stream-relay-permanent.md](stream-relay-permanent.md).
- **No captcha and no attempt window**, for the recorded admin-area departure: every write is behind an admin session, the edit permission and a fresh antiforgery pair, and `RejectsCsrfAsync()` runs before any body is read.
- **The permissions are `ViewVideoOnDemand = 16384` and `EditVideoOnDemand = 32768`.** The write key is one above `smallint`, which is why `user_group_permissions.permission` was widened to `integer` by `WidenUserGroupPermission`; before that the base group stored a wrapped negative grant and every endpoint answered 403. The startup seeder grants the pair to the base Administrators group; **an existing custom administrator group has to be granted them by hand**, the same note the audio pair carries.
- **A category cannot be deleted while a video is filed under it.** `ContentCategoryRepository.CountContentAsync` counts video streams, audio streams and on-demand videos, and the refusal says "item(s)" rather than "stream(s)".
- **Migrations**: `AddVideoOnDemand` creates `vod_items` (the arrays, the date, the numeric rating, the FK to `content_categories` with `RESTRICT`, the unique name index and the filter/sort indexes). No permission migration: the catalog is code.
- **Verified by running**: `dotnet build` clean, **210** unit tests and **126** integration tests green (10 for this resource: CRUD/metadata, name scope, field refusals, list/filter/sort/paging, bulk partial success, mixed import, category in-use, the transcode stub, play redirect and unplayable source, CSRF and permission), and `dotnet ef migrations has-pending-model-changes` reports no changes.

Layering follows the usual split: `VodItem` in `Fluxy.Core/Vod/Models/`, `VodListItem`/`VodPage`/`VodTranscodeAvailability` in `ReadModels/`, the commands (`NewVodItem`, `VodItemPatch`, `VodItemWrite`, `BulkVodOperation`, `NewVodImport`), outcomes, enums (`VodStatus`, `VodType`, `VodAction`, `BulkVodAction`, the sort pair, the import status and the transcode pair), limits in `Utils/`, and `IVodService`/`IVodBulkService`/`IVodImportService`/`IVodTranscodeService`/`IVodRepository` in `Interfaces/` and `Repositories/`; `VodService`/`VodBulkService`/`VodImportService`/`VodTranscodeService` and `VodRules` in `Fluxy.Application/Vod/`; the entity, configuration and repository in `Fluxy.DataAccess`; the contracts in `Fluxy.API/Contracts/Vod/`, and `VideoOnDemandController` / `VideoOnDemandBulkController` / `VideoOnDemandImportController` / `VideoOnDemandTranscodesController` in `Fluxy.API/Controllers/Content/`.
