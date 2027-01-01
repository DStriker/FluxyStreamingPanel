> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## Stream archive and timeshift (P3c): recording, retention, recovery and `/timeshift`

P3c replaces the P3b no-op archive seam with real local recording for `Permanent` streams,
durable archive index/manifests, per-stream retention and the public guarded
`GET /timeshift/{access}/{streamId}/{durationMinutes}/{startDate}` archive reader. P4 portal/MAC
token minting, P5 browser player/archive UI, remote archive-server execution, `DelayMinutes`,
archive HLS packaging and a fixed global 3-day retention rule remain out of scope.

### Recorder process and FFmpeg 9.1 arguments

- Only a `Permanent` stream whose row is `Running`, has a supervised live process and
  `ArchiveDays > 0` starts a recorder; `ArchiveDays = 0`/non-Permanent starts nothing and records
  nothing. The hook runs after P3b output readiness/`ActiveSource` and stops/finalizes before the
  stream supervisor cleans or terminates generated output.
- The recorder is a second managed FFmpeg 9.1 child launched through the existing
  `IStreamProcessRunner`/`StreamProcessSpec` with `ArgumentList`, no shell and server-derived paths
  only. Each recorder attempt first calls `IStreamProcessRunner.CheckAsync`; a missing/wrong-version
  executable or a probe exception is treated like start failure (generic `StreamProblem`, backoff,
  retry while active). Its input is the stream's local generated HLS playlist
  `{StreamDirectory}/hls/index.m3u8` (never a second upstream pull). `FfmpegArgumentBuilder.BuildArchiveRecorder`
  emits `-hide_banner -nostdin -loglevel warning -live_start_index -1 -i <playlist>`,
  `-map 0:v? -map 0:a? -c copy -f segment -segment_time <ArchiveChunkSeconds> -segment_format mpegts
  -reset_timestamps 1 -segment_start_number 0 -segment_list_type csv -segment_list_flags +live
  -segment_list <ingest>/segments.csv -y <ingest>/chunk_%06d.ts`.
- The working directory and `OutputMarker` are `{OutputRoot}/archive/.ingest/{streamId:N}`. The
  recorder PID is persisted in the nullable internal `video_streams.archive_recorder_pid` column
  (never exposed in admin DTOs; connection-log `BroadcastPid` remains the stream `ProcessPid`).
  If the PID save fails the started child is terminated.
- Recorder failure is independent of the stream: an unexpected exit/cannot-start finalizes the last
  committed recording, clears PID, records one generic `StreamProblem` (`Archive recorder stopped
  unexpectedly.` / `Archive recorder failed to start.`), waits existing
  `RestartBackoffMilliseconds`/`MaxBackoffMilliseconds` and retries while the archive run remains
  active; the stream continues. Admin stop/finalize records no problem. Logs carry stream id, PID,
  run/recording id, exit code and error type only.

### Configuration

`Streaming` (section name `Streaming`, no new root option) adds five keys beside the P3b values:

| Key | Default | Meaning |
| --- | --- | --- |
| `ArchiveChunkSeconds` | `2` | FFmpeg segment target; `-c copy` keyframes may make actual chunks longer |
| `ArchiveComposerPollMilliseconds` | `250` | CSV poll interval of the composer |
| `ArchiveMaxRecordingMinutes` | `360` | Hard cap of one archive file; a new file with the same bucket metadata starts |
| `ArchiveRetentionSweepSeconds` | `300` | Periodic retention/orphan sweep cadence |
| `ArchiveOrphanGraceMinutes` | `60` | Grace before an unreferenced recording file is removed by the periodic orphan sweep |

Archive storage is derived under `{Streaming:OutputRoot}/archive`; no separate root setting exists.

### Ingest chunks, composer, EPG/hourly splitting and manifests

- `ArchiveOutputStore` owns `{OutputRoot}/archive`:
  `IngestDirectory(streamId) = {ArchiveRoot}/.ingest/{streamId:N}`,
  `RecordingDirectory(streamId) = {ArchiveRoot}/streams/{streamId:N}/recordings`,
  `RecordingPath = .../{recordingId:N}.ts`, `ManifestPath = {RecordingPath}.ts.json`. Every segment
  is a GUID or validated `chunk_NNNNNN.ts`; paths are canonicalized and containment-checked.
- `ArchiveRecordingComposer` polls `segments.csv`. A missing CSV is the expected "nothing yet" state;
  an existing CSV that cannot be read (I/O/access error) is a run failure (finalize last good,
  problem/retry), not silently treated as empty. Malformed CSV lines are skipped; an invalid
  non-monotonic or non-positive chunk sequence fails the run safely (truncates any uncommitted tail
  to the last manifest byte total, finalizes the last good chunk, supervisor records a problem and
  retries). A chunk is committed only when its file exists, is non-empty and is not the highest
  numbered active CSV entry; after the recorder exits/flushes all valid complete entries are
  committed and the final active chunk is discarded. Chunks are never cut.
- Absolute times are `recorderStartedAtUtc + relative CSV seconds`; `chunkEnd > chunkStart` and
  monotonic non-overlapping order are enforced. For each committed chunk start the bucket is:
  - the active programme of the stream's exact `(EpgSourceId, EpgChannelKey)` lookup in `epg_data`
    (`StartDate <= t < EndDate`, deterministic latest-`StartDate`/lowest-`Id` tie-break), keyed by
    `(EpgProgramme, programme.StartDate, programme.EndDate)`, snapshotting programme id/title/
    start/end/source/channel key with no FK to EPG tables;
  - otherwise hourly using `ISettingsSnapshotProvider.ApplicationSnapshot.DefaultTimeZone` (UTC
    fallback when the zone id is invalid): local wall-clock date/hour plus the instant's UTC offset,
    so a DST repeated hour has distinct keys. EPG gaps fall back to hourly.
- An EPG programme change, EPG gap/hourly rollover or `ArchiveMaxRecordingMinutes` cap (checked
  before appending: `chunkStart - activeStartedAt >= cap`) finalizes the active file and starts a
  new recording GUID with the new/continuing bucket metadata. The cap may overshoot by at most one
  chunk.
- On the first committed chunk an `archive_recordings` row is inserted active (`ended_at NULL`,
  `size_bytes 0`, kind/programme snapshot). Each chunk appends bytes in order, atomically writes
  the sidecar manifest `{"version":1,"recordingId","streamId","chunks":[{start,end,byteOffset,byteLength}]}`
  (temp file in the same directory then move), then deletes the consumed ingest chunk. On bucket
  change/stop/exit/cap the row is finalized with `ended_at = last chunk end` and
  `size_bytes = manifest total`; the manifest is then immutable. No committed chunk means no row or
  file. I/O or manifest failure truncates the media to the last manifest total, finalizes the last
  good chunk and fails the run.

### Durable index, single migration and storage

- One migration `AddArchiveRecordings` adds:
  - `archive_recordings` — `id uuid` PK, `stream_id uuid NOT NULL` FK to `video_streams`
    `ON DELETE CASCADE`, `started_at`/`ended_at` (`timestamptz`, nullable end), `size_bytes bigint`,
    `kind smallint` (`ArchiveRecordingKind`: `EpgProgramme = 1`, `Hourly = 2`), programme snapshot
    columns `programme_epg_data_id`, `programme_title` (varchar 500), `programme_start`,
    `programme_end`, `epg_source_id`, `epg_channel_key` (varchar 200), audit `created_at`/`updated_at`,
    indexes `(stream_id, started_at)` and `(stream_id, ended_at)`; no FK to `epg_data`/`epg_sources`;
  - nullable internal `video_streams.archive_recorder_pid integer`.
  `Down` drops the table and column; no other schema, permission or failure-reason enum change.
- The media/manifest paths are derived from GUIDs only; no route/query/DB path string becomes a
  filesystem path. Active rows (`ended_at NULL`) are never served by timeshift. The manifest is the
  media time-to-byte map, not a second lookup index.

### Startup recovery, graceful shutdown and orphans

- `ArchiveRecordingHostedService` is registered before `StreamProcessSupervisor` in `Program.cs`:
  startup recovery runs first and on shutdown the supervisor's archive stop hooks run first, then
  this hosted service stops any remaining recorder. `ArchiveRetentionSweeper` is registered after.
- Startup recovery reads streams with a persisted archive recorder PID, inspects each with
  `IStreamProcessRunner.InspectAsync(pid, IngestDirectory(streamId))`, terminates only verified
  managed recorders, never kills live unverified PIDs (logged), and clears stale/unverified PIDs.
  A dead (missing) PID is cleared; a verified PID is cleared only after termination is confirmed by
  a follow-up inspection; an inspect/terminate failure or unconfirmed termination keeps the PID so
  the next startup reconciliation retries. For every still-active `archive_recordings` row it loads the derived manifest/media; a valid
  ordered chunk list and existing media truncates the file to the manifest's final
  `byteOffset + byteLength`, finalizes at the last chunk end/size; missing/corrupt/empty entries
  delete the row first then files. All `.ingest/*` dirs are cleaned and the retention/orphan startup
  sweep runs.
- Graceful shutdown cancels/terminates every remaining recorder tree, flushes/finalizes active
  rows, clears PIDs best effort and cleans ingest; no recorder is intentionally left running.
  Normal stop/disable waits within a bounded budget covering recorder termination grace, a
  fixed 5-second kill-confirmation allowance and a composer flush/finalization allowance. If that
  budget is genuinely exceeded the loop is still running, so the stop hook logs the stream id and
  leaves the persisted PID and ingest directory untouched for the next startup reconciliation (it
  never clears PID or cleans ingest while the loop is active).
- The retention sweep and startup recovery remove `*.ts`/`*.ts.json` under recording directories
  not referenced by any active or completed index row once older than
  `ArchiveOrphanGraceMinutes` (startup may remove unreferenced files immediately after recovery);
  files referenced by an active row are never deleted. Stale atomic manifest temp siblings
  (`{recordingId:N}.ts.json.tmp-{guid:N}`) are included in orphan cleanup and removed once past the
  grace window (or immediately at startup). Stale `.ingest/{streamId}` directories with
  no live/persisted recorder are removed.

### Per-stream ArchiveDays retention

- `ArchiveRetentionService` + hosted `ArchiveRetentionSweeper` run at startup and every
  `ArchiveRetentionSweepSeconds`. For a stream with `ArchiveDays > 0` that is still `Permanent`,
  completed rows with `ended_at < now - ArchiveDays days` are deleted (records ending exactly at
  the cutoff remain). For a stream that is missing, non-Permanent or has `ArchiveDays <= 0`, all
  completed rows/files are purged. Active rows (`ended_at NULL`) are never deleted.
- Per row deletion is row-first then best-effort media/manifest delete, so a deleted row never
  points at a served file; the orphan sweep retries failed file deletes. Per-stream/per-row errors
  are logged with id/error type and the sweep continues; no failure crashes the host. A transient
  stream-row read failure skips that stream and deletes nothing (it is never confused with a
  missing/disabled stream that should be purged).
- `ArchiveDays = 0` immediately blocks archive visibility (timeshift target lookup requires
  `ArchiveDays > 0`) and cancels/ends live timeshift clients via the config-change hook; the next
  sweep purges its data. There is no fixed global 3-day rule.

### Public `/timeshift`

- Route: `GET /timeshift/{access}/{streamId}/{durationMinutes}/{startDate}` in
  `Fluxy.API/Controllers/Streaming/TimeshiftController.cs`, GET-only behind the P0 guard with
  `[PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, "timeshift_not_found", "There is no playable archive for this request.")]`.
  `access` accepts a 32-hex playlist id or a MAG MAC plus `play_token` (MAC links are accepted now
  for P4 consistency). Every refusal is neutral `404 timeshift_not_found` with
  `Cache-Control: no-store`; failure rows record the guard address, route `access` (never token),
  an existing failure reason and the generic description `"The requested archive is not available."`.
- Parameters: `durationMinutes` is strict ASCII decimal digits `1..10080`; `startDate` is strict
  ISO-8601 `yyyy-MM-ddTHH:mm:ss` with up to 7 fractional digits and an explicit `Z`/`±HH:mm` offset,
  normalized to UTC; the route segment is framework-decoded once (`:`/`+` percent-encoding accepted;
  date-only/missing offset/spaces/extra text/invalid calendar refused). Window is
  `[startUtc, startUtc + duration)` with overflow checked and `endUtc <= TimeProvider.GetUtcNow()`.
- Visibility/order: resolve subscription detail and effective bouquets; `FindArchiveTargetAsync`
  requires the stream in an effective bouquet, `Type = Permanent`, `Status = Running`,
  `ArchiveDays > 0` and returns `{ Id, ProcessPid }`. Malformed/unknown/foreign/hidden/stopped/
  non-Permanent/archive-disabled targets answer `unknown_id`. The effective output formats must
  allow MPEG-TS (`OutputMpegTs`); otherwise `auth_failed`; malformed/out-of-range duration/startDate
  also `auth_failed`. Future/partially future windows, uncovered windows, gaps and unreadable
  manifests answer `stream_unavailable`. No connection row opens before all validation passes.
- Coverage/chunks: list completed rows overlapping the window ordered by `started_at, id`; require
  contiguous full coverage (`first.started_at <= start`, each next `started_at <= cursor`, final
  `ended_at >= end`). Each covering row's manifest/media must pass validation (version 1, matching
  ids, >=1 chunk, monotonic non-overlapping times, contiguous byte offsets from 0, total <= actual
  file length). Select every whole chunk overlapping the window, snapped **outward** (first chunk
  start <= window start, last end >= window end, adjacent chunk `next.start <= prev.end`); logical
  byte length is the sum of selected chunk byte lengths and logical byte 0 is the first selected
  chunk. `TimeshiftArchiveBody` reads forward-only across chunk/file boundaries with lazy
  read-only `FileShare.ReadWrite | FileShare.Delete` access; missing/short files throw mid-stream
  after headers, ending the row without a second status or path leak.
- Response: `Content-Type: video/mp2t`, `Cache-Control: no-store`, no `Content-Disposition`, no 302.
  Shared single-range `ByteRange.TryParse`/`Resolve`: none → `200` with `Content-Length` and
  `Accept-Ranges: bytes`; valid satisfiable → `206` with
  `Content-Range: bytes start-end/total`, `Content-Length`, `Accept-Ranges: bytes`; valid
  unsatisfiable → `416` with `Content-Range: bytes */total`, empty body, no-store, **no failure row
  and no connection row**; malformed/multiple ranges are ignored as full `200`.
- Accounting: a valid request opens one `connection_logs` row only after coverage/Range resolution
  with `ConnectionStreamKind.Timeshift = 5` (existing enum value, no migration), `StreamId` = video
  stream id, `ServerId = MainServer.Id`, client/network snapshot, `BroadcastPid = stream.ProcessPid`
  and effective max connections; it counts in all live-connection limits (`current >= max` →
  neutral `404 too_many_connections`, no row/bytes), is cancelled/stamped by reset-all, and
  `ReadTitlesAsync` resolves the video stream name. Per-connection kill stays a 405 fence.

### Lifecycle, registry kinds and config-change side effects

- `IActiveRelayRegistry` entries carry the connection's `ConnectionStreamKind`; `TryRegister` takes
  the kind and `CancelForStream(streamId, kind)` filters by it while the all-kind overload remains.
- `StreamProcessSupervisor` runs the archive stop hook **before** terminating the stream process or
  cleaning the generated output directory in Stop, Restart, Teardown, unexpected process exit and
  host shutdown. Stop additionally cancels/ends `Timeshift` registry entries/rows because a stopped
  stream is inactive; Restart and unexpected process exit cancel/end only live `VideoStream`
  connections and keep completed-archive timeshift viewers. Teardown (delete/type change) also
  cancels/ends Timeshift entries/rows after the archive hook; the cascade deletes archive rows and
  files become orphans.
- `VideoStreamService.UpdateAsync` calls `IArchiveRecordingHook.OnStreamConfigurationChangedAsync`
  best-effort after a successful save when the old or new type is Permanent and type or
  `ArchiveDays` changed (single and bulk updates go through it). The hook reloads the row: disabling
  (`ArchiveDays <= 0`) or non-Permanent stops/finalizes the recorder, cancels Timeshift clients and
  ends their live rows; enabling a Permanent Running row with a live process starts a recorder run
  that waits/retries until the local HLS playlist is ready; an already-active recorder is kept.
  Hook failure never rolls back the catalogue write. `DeleteAsync` continues through
  `TeardownAsync`.
- `ArchiveRecordingHook` is the production DI registration (`NullArchiveRecordingHook` is test-only).
  `ArchiveOutputStore`, `ArchiveBucketPolicy`, `ArchiveRecordingComposer`,
  `ArchiveRecorderSupervisor`, `ArchiveRecordingHook`, `ArchiveRecordingHostedService`,
  `ArchiveRetentionService`, `ArchiveRetentionSweeper` and scoped `ITimeshiftService` are wired in
  `AddApplicationServices`; `Program.cs` orders the hosted services archive recovery →
  stream supervisor → HLS sweeper → transcode coordinator → archive retention sweeper.

### Security, no-store, no-leak and non-goals

- All archive/recording paths are server-derived GUIDs and containment-checked; manifest/file
  reads validate structure and length before bytes; no request/DB path string addresses a file.
  FFmpeg uses the pinned 9.1 executable through the existing runner with no shell/client arguments.
- Every `/timeshift` response/refusal and `Content-Range` answer is `Cache-Control: no-store`;
  no source URL, archive/ingest path, manifest content, command line, stderr, token or secret
  appears in responses, failure rows or logs; missing/corrupt data fails closed neutral 404 or
  mid-stream abort. There is no admin archive API/UI or archive download/browse route; `/timeshift`
  is the only public reader.
- No new package, permission, failure-reason enum member or second migration; `Timeshift = 5`
  already existed from P3a. Real FFmpeg 9.1 recording smoke is optional only when the binary is
  already installed (otherwise `not_run`, nothing installed/downloaded); synthetic-file tests and
  host boot cover the archive path.

### Frontend proxy plumbing

`FluxyFrontend/vite.config.js` adds `'/timeshift'` to `backendPaths`, and
`scripts/vite-proxy-core.mjs` adds it to `PLAIN_PASS_THROUGH_PATHS` (plain pass-through, no `Accept`
split; `PUBLIC_PREFIX_ALLOWLIST` already lists `/timeshift`). Proxy-core Vitest assertions cover the
new prefix and `probe:paths` stays green. No UI, locale, route, query hook or render-probe change.


## P4 note

P4 does not add `/timeshift` create_link plumbing or change archive behavior. Because timeshift
MAC links verify the same `Subscription.PlayToken`, a portal `create_link` rotation invalidates
older MAC+token timeshift URLs as well; playlist-id timeshift links without a token are
unaffected. `/timeshift` remains a Vite plain pass-through.
