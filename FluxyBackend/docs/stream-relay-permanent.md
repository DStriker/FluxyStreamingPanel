> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## Stream relay permanent (P3b): ffmpeg 9.1, supervision, generated TS/HLS and transcode jobs

P3b implements the previously deferred video kinds (`Permanent`, `OnlineSeries`, `VodPlaylist`,
`FilePlaylist`) as real local ffmpeg broadcasts, serves their output through the existing `/live`
guard, replaces the VOD/episode transcode stubs with real asynchronous jobs, and defines the
archive seam. P3c (`stream-archive-timeshift`) now replaces that seam with real recording,
storage, index/recovery, retention and public `/timeshift` reading — see
[stream-archive-timeshift.md](stream-archive-timeshift.md). `DelayMinutes`, the remote multi-server
agent, P4 portal/token minting and P5 browser player remain out of scope.

### FFmpeg 9.1 configuration and availability

- Approved host dependency: **FFmpeg 9.1 "Gauss"** (released 2026-11-20; ffmpeg.org/download.html).
  It is a configured host executable, never bundled, downloaded or installed by the application.
- `StreamingOptions` (`Fluxy.Core/Streaming/Options/StreamingOptions.cs`, section `Streaming`):
  `FfmpegPath` default `ffmpeg` (absolute path or executable resolved by PATH), `OutputRoot` default
  `streaming` resolved absolute against the API content root by `Program.cs` exactly like
  `Backups:Directory`, and tunables `HlsSegmentSeconds=4`, `HlsListSize=10`,
  `OutputReadyTimeoutSeconds=10`, `HlsSessionIdleSeconds=30`, `HlsSweepSeconds=5`,
  `FfmpegProbeTimeoutSeconds=5`, `AttemptBackoffMilliseconds=2000`,
  `RestartBackoffMilliseconds=5000`, `MaxBackoffMilliseconds=30000`, `StopGraceSeconds=5`.
  The required version is a code constant (`StreamingOptions.FfmpegVersion = "9.1"`), not a setting.
- `IStreamProcessRunner.CheckAsync` runs `<FfmpegPath> -version` without a shell (timed), reads the
  first stdout/stderr line and accepts only `^ffmpeg version 9\.1(?:$|[ .-])`. Availability carries
  `Reason` `Missing`, `VersionMismatch`, `ProbeFailed` or `None`. Startup logs one clear warning when
  unavailable; generated start/restart answers `503 video_stream_process_unavailable`, transcode
  availability reports `available: false` and POST answers `503 transcode_not_configured`. The
  production runner is `LocalStreamProcessRunner`; no production no-op exists and tests replace the
  runner with a fake. `appsettings.json` carries the `Streaming` section with defaults and a comment.

### Process runner, safety and argument construction

- `IStreamProcessRunner` / `IStreamProcessHandle` / `IStreamProcessSupervisor` live under
  `Fluxy.Core/Streaming/Interfaces` with `StreamProcessSpec`, `ManagedProcessInspection`,
  `ManagedProcessState`, `RestreamInput`, `GeneratedStreamPlan`, `StreamArchiveContext` under
  Models/Outcomes/Enums. `LocalStreamProcessRunner` starts every child with
  `ProcessStartInfo.ArgumentList`, `UseShellExecute = false`, no shell interpolation, drained
  stdout/stderr bounded tails, closed stdin, and `Kill(entireProcessTree: true)` after the grace
  period. `InspectAsync` verifies the configured executable image and the unique output marker
  (Linux `/proc/<pid>`; Windows process image plus native command-line read. A rooted configured
  path is canonicalized through symlinks and Windows 8.3 long-path resolution on both sides before
  full-path comparison, with `.exe` normalization; the normalized process/image stem is used only
  when the OS exposes no image path) before a PID is ever considered killable;
  unverified live processes are never killed. Every P3b operational log carries ids/PID/exit code
  and the exception type name only — never exception objects/messages, source URLs or secrets.
- `FfmpegArgumentBuilder` (`Fluxy.Application/Streaming/Utils`) builds global
  `-hide_banner -nostdin -loglevel warning`, restream input options, input, profile/filter output
  options, optional logo overlay graph and HLS or transcode muxer arguments. The single wire-name
  table lives in `Fluxy.Core/Transcoding/Utils/TranscodingProfileWireNames.cs` and the API parser
  delegates to it. Copy/default/none sentinels emit no flag; null fields omit flags; bitrate/CRF/
  scale/aspect/framerate/audio/threads/redaction/logo/restream map as documented in
  `admin-transcoding-profiles.md`.
- Source rules (`StreamSourceRules`): no CR/LF/NUL in any argument; Permanent stream URLs use the
  scheme allowlist `http`, `https`, `rtsp`, `rtsps`, `rtmp`, `rtmps`, `udp`, `rtp`, `srt` with a
  valid host (udp/rtp require an IP literal and explicit port); playlist entries are HTTP/HTTPS
  URLs or readable local files resolved against the content root; concat list lines are
  server-generated with single-quote escaping and invalid entries skipped. No client request input
  becomes an ffmpeg argument or path.

### PID migration, admin lifecycle and reconciliation

- Exactly one migration: `AddVideoStreamProcessPid` adds nullable `process_pid integer` to
  `video_streams` (`Down` drops it); `VideoStream.ProcessPid`/`VideoStreamEntity`/configuration map
  it and it is internal persistence only (no admin DTO/UI field, no write command).
- `StreamProcessSupervisor` (singleton + hosted service) owns per-stream state. Generated-family
  `POST /admin/video-streams/{id}/start|stop|restart` and bulk actions are real lifecycle operations:
  start probes FFmpeg, builds a plan, launches the process, persists `Running` + PID and updates
  `ActiveSource` when Permanent output first becomes ready; starting a live supervised stream is an
  idempotent success keeping its PID; stop persists `Stopped` first, cancels loops, registry entries
  and HLS sessions, ends live `VideoStream` connection rows of that stream, terminates the process
  tree, clears PID/`ActiveSource` and cleans output (a PID that cannot be confirmed terminated is
  kept for reconciliation); restart checks availability first (503 leaves the existing process
  untouched), refuses to start a new process if the previous termination cannot be confirmed
  (answers `503 video_stream_process_unavailable` without cancelling the existing stream's public
  connections), then replaces the process and answers `video_stream_restarted`. Delete of a
  generated row, a PATCH kind change away from/into a generated kind, bulk delete/change-type and
  an import overwrite of a live row tear down the stream's runtime by stream id before the
  catalogue write (even if no row remains), ending public connections and clearing
  PID/`ActiveSource`. If that termination cannot be confirmed, the mutation is refused with
  `503 video_stream_process_unavailable`, the row PID/`ActiveSource`, supervisor tracking, output
  and live connections stay untouched, and reconciliation still owns the process; a failed
  catalogue save after a confirmed teardown restores a previously running generated stream. An
  import refused for an unconfirmed teardown answers the same `video_stream_process_unavailable`
  and writes nothing; when a later row's teardown fails or throws in a multi-row import, rows
  already torn down are restored best effort. A start on a retained live handle (for example
  after an unconfirmed teardown/restart) is the idempotent `video_stream_started` answer keeping
  that PID and tracking, never a duplicate launch. The 503 code is
  `video_stream_process_unavailable` with the generic neutral sentence that the stream process is
  unavailable on this server, used for start/restart configuration refusal and process-stop
  failures alike. Success codes stay
  `video_stream_started`/`_stopped`/`_restarted`; unavailable FFmpeg maps to
  `503 video_stream_process_unavailable` (also per row `ok: false` in bulk). Stop does not need
  FFmpeg. `OnDemand`/`Redirect` keep P3a row-status behavior, and create/PATCH `status` stays a row
  write only (accepted tradeoff: use start/stop/restart to control processes; a Running generated
  row without ready output answers `/live` as `stream_unavailable`).
- Unexpected process exit clears PID/`ActiveSource`, cancels that stream's public connections,
  ends live rows, cleans output, writes one generic `StreamProblem` through
  `IStreamProblemService.RecordAsync` and retries/fails over with backoff while the row remains
  Running. Admin stop never writes a problem.
- Startup reconciliation queries generated-family rows plus any row with a non-null PID: verified
  managed PIDs are killed, dead PIDs ignored, unverified live PIDs logged and never killed, all
  stale/unverified PIDs cleared (non-generated PIDs cleared without killing); Running generated
  rows are cleaned and relaunched, Stopped rows stay stopped. Graceful host shutdown cancels loops,
  terminates every child tree, best-effort clears PIDs and leaves `Status` unchanged. Execution is
  local/main only; `PreferredServerId`, `TranscodingServerId` and `ArchiveServerId` remain metadata.

### Stream families, output layout and public serving

- Permanent runs one ffmpeg process per attempt over ordered validated `Sources`; source failure
  before/after readiness records generic `Permanent stream source failed.` / `Permanent stream
  process stopped unexpectedly.`, advances to the next source; an exhausted pass without a working
  source records `No permanent stream source is available.` and waits exponential backoff
  (AttemptBackoff -> max) before retrying from the first source; backoff resets after ready output.
  `ActiveSource` is updated best-effort only on readiness.
- `OnlineSeries`, `VodPlaylist` and `FilePlaylist` build one ordered server-side concat list and run
  one ffmpeg process with `-f concat -safe 0 -stream_loop -1 -i <streamDir>/playlist.txt`. VodPlaylist
  uses existing `Active` items in stored order; FilePlaylist uses readable local regular files in
  stored order; OnlineSeries requires an Active series and uses Active episodes ordered by
  `SeasonNumber`, `EpisodeNumber`, `Id`. No usable entry records `<Kind> stream has no usable
  source.` with backoff; unexpected exit records a generic stopped problem and restarts the same list
  with backoff; `ActiveSource` is not written. Plans are captured at start/restart (no hot reload).
- One ffmpeg process writes `{OutputRoot}/streams/{streamId:N}/hls/index.m3u8` and
  `seg_%06d.ts`. `StreamingRepository` maps the four generated kinds to
  `RelayDeliveryMode.Generated = 4` (keeping `Deferred` reserved and unused), and `StreamRelayService`
  delegates them to `GeneratedStreamService` after the existing visibility/plan/type gate.
  `/live/{access}/{streamId}/ts` and `/live/{access}/{streamId}/hls` (plus the new guarded
  `/live/{access}/{streamId}/hls/{segment}` route) open one connection row with
  `BroadcastPid = current ProcessPid`:
  - TS opens the row, waits for a complete listed segment within `OutputReadyTimeoutSeconds`, then
    streams a live MPEG-TS body assembled from segments (highest listed segment first, follows new
    segments, skips rotated-away ones, ends on client abort/reset/stop/process exit) with
    `Content-Type: video/mp2t`, chunked/no Content-Length, no `Accept-Ranges`, ignored Range and
    no-store.
  - HLS entry opens the row and, when ready, registers an HLS session keyed by the connection id and
    returns an internal relative `302` to the same path with `session=<connectionId>` appended to the
    existing query (`play_token`/`token` preserved). Sessionized playlist fetches validate/touch the
    session, rewrite safe `seg_NNNNNN.ts` lines to carry `session` and the sanitized access query,
    and answer `application/vnd.apple.mpegurl` + Content-Length + no-store without opening a row.
    Segment fetches require a valid uncancelled session, strict `^seg_[0-9]{6,12}\.ts$` name
    (widened to accept 7+ digits after 999999 while staying bounded) and path
    containment (traversal/symlink escape refused), serve the immutable file full `200` with
    `video/mp2t`, Content-Length and no-store, and never amplify failure rows.
  - `HlsSessionSweeper` (interval `HlsSweepSeconds`) removes sessions idle past
    `HlsSessionIdleSeconds` (or whose registry token was cancelled), unregisters them and completes
    rows idempotently. Reset-all cancels the HLS/TS registry token and stamps the row; stop/process
    exit cancels and ends rows. `IActiveRelayRegistry.TryRegister` carries `streamId` and
    `CancelForStream`; `IConnectionLogRepository.EndAllLiveForStreamAsync` stamps live rows of one
    stream immediately. Every refusal is the neutral no-store `404 stream_not_found`;
    stopped/hidden/foreign/unknown stay `unknown_id`, type/plan gates stay `auth_failed`, and a valid
    Running stream without ready output ends its opened row and records `stream_unavailable`.
  - `RelayOutcomeKind.SessionRedirect` carries the HLS session redirect; `RelayRequest` carries the
    optional `session` and raw access query. No source URL, profile content, command line, stderr or
    token is exposed in responses, failure rows or logs.

### VOD and episode transcode jobs

- Routes/bodies are unchanged: `GET /admin/video-on-demand/transcode-formats`,
  `GET /admin/video-on-demand/{id}/transcodes`, `POST /admin/video-on-demand/{id}/transcodes`
  (`{format}`), and the mirroring `/admin/series/transcode-formats` and
  `/admin/series/{seriesId}/episodes/{episodeId}/transcodes` routes. Availability is
  `{ available, formats, job? }` where `available` is true iff FFmpeg 9.1 probes and `job` is the
  latest in-memory snapshot `{ state: "running"|"succeeded"|"failed", format, startedAt,
  finishedAt?, errorCode?, message? }` (no job table/row; single-node process lifetime). POST order
  stays CSRF -> existence -> format -> service: new job `202 transcode_started`, duplicate item job
  `409 transcode_in_progress`, unavailable FFmpeg `503 transcode_not_configured`, invalid format
  `400 validation_failed`, missing item `404`.
- `TranscodeJobCoordinator` enforces one running job per (`("vod", id)` / `("episode", id)`) key
  atomically, allows unrelated items in parallel, tracks the latest snapshot, cleans stale
  `{OutputRoot}/.tmp/transcodes/*` at startup and cancels/kills active jobs on shutdown (bounded).
  `TranscodeSourceAcquirer` downloads absolute http/https sources through the named
  `TranscodeSource` client (manual redirects max 3, http/https only, only 200 accepted, 10s
  headers timeout, streamed to per-run temp) or resolves an absolute/content-root-relative readable
  local file (never overwritten/deleted by the job).
- `TranscodeJobExecutor` reloads the catalogue row/profile snapshot (VOD item
  `TranscodingProfileId`; episode parent `SeriesItem.TranscodingProfileId`), runs ffmpeg with the
  container muxer to `{runDir}/output.<ext>` in `{OutputRoot}/.tmp/transcodes/{runId}/`, moves the
  output under `{OutputRoot}/transcodes/vod/{vodId}/{runId}.<ext>` or
  `transcodes/episodes/{episodeId}/{runId}.<ext>`, then atomically switches `Source` and
  `Type=Relay` only when the row's source/profile (and for episodes parent series profile) are
  unchanged (`source_changed` otherwise; the new output is deleted and the row remains untouched).
  On success a prior source is deleted only when it is a managed output under that same item's
  transcode directory; operator-supplied originals are never deleted. Temp run directories are
  cleaned on success and failure. Safe codes/messages: `source_unavailable`, `transcode_failed`,
  `source_changed`, `ffmpeg_unavailable`, `cancelled` with fixed generic sentences; no URL, path,
  stderr or exception text goes on the wire; logs carry ids/exit code/error type only.

### Archive seam (P3b hook, implemented by P3c)

`IArchiveRecordingHook` (`Fluxy.Core/Streaming/Interfaces`) is called around Permanent
start/ready, stop/exit/restart/shutdown and after successful archive/type configuration changes.
The start hook fires once the Permanent output first becomes ready (after the `ActiveSource`
update), not at process launch, and P3c orders the stop hook **before** process termination/generated
output cleanup in Stop, Restart, Teardown, unexpected process exit and host shutdown. Since P3c the
production registration is `ArchiveRecordingHook` (not the no-op): for a Running Permanent stream
with `ArchiveDays > 0` it runs a separate local FFmpeg 9.1 recorder fed from the generated HLS
playlist, composes chunks into EPG-programme/hourly archive `.ts` files with manifests and
`archive_recordings` rows, applies per-stream `ArchiveDays` retention, recovers recorder PIDs/active
rows at startup and serves `GET /timeshift/...`. `ArchiveDays = 0`/non-Permanent produces no
recording and cancels/ends Timeshift clients; recorder failure never stops the stream. `DelayMinutes`
is not applied; `ArchiveServerId` remains metadata. See
[stream-archive-timeshift.md](stream-archive-timeshift.md).

### Scope guard

- No frontend UI/route/locale/probe changes are required; existing start/stop/restart and
  transcode actions call the real backend and `/live` proxy entries stay in place. P3c adds only
  the `/timeshift` Vite proxy plumbing and its tests.
- No new package, permission, failure-reason enum value, job table or second migration. P3b's
  schema change is `AddVideoStreamProcessPid`; P3c adds `AddArchiveRecordings` separately.
- Tests: unit coverage for options/wire-names/probe/argument building/source rules/output store/
  HLS registry/live TS body/spec builder/transcode coordinator/acquirer/runner selection; integration
  coverage with a fake `IStreamProcessRunner` over the real HTTP pipeline for admin lifecycle,
  PID persistence, reconciliation/shutdown, Permanent failover/ActiveSource/problems, playlist
  sequencing, generated TS/HLS sessions/segments/idle/reset/gates/visibility, transcode jobs
  (202/409/503/400/404, success/failure/source-changed/concurrency) and archive hook ordering;
  P3c adds the archive/timeshift suites in [stream-archive-timeshift.md](stream-archive-timeshift.md).


## P4 note

PlayToken links minted by portal `create_link` use the same P3a/P3c MAC + `play_token`
verification; rotation of `Subscription.PlayToken` invalidates older links immediately while
playlist-id links stay valid. No permanent-stream route behavior changed.
