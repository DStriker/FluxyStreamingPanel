# Stream relay on demand (P3a)

The public stream endpoints behind the P0 guard: `/live`, `/audio`, `/vod` and `/series`.
P3a relays raw source bytes in-process and redirects where configured; for raw targets it runs
**no ffmpeg, no transcoding, no HLS packaging/TS conversion, no restream settings and no remote
server routing**. P3b (`stream-relay-permanent`) adds real ffmpeg 9.1 processes for video
`Permanent`, `OnlineSeries`, `VodPlaylist` and `FilePlaylist` and serves their generated HLS/TS
packages through `/live` — see [stream-relay-permanent.md](stream-relay-permanent.md). P3c
(`stream-archive-timeshift`) adds archive recording/retention/recovery and the public `/timeshift`
archive reader — see [stream-archive-timeshift.md](stream-archive-timeshift.md); `DelayMinutes`,
remote archive agents and the portal/player UI (P4/P5) remain out of scope. No survey/player/portal
JavaScript is served here.

## Routes and dual access

`Fluxy.API/Controllers/Streaming/StreamRelayController.cs` declares four GET-only actions with no
class `[Route]` and no `:guid` constraints:

| Route | Target |
| --- | --- |
| `GET /live/{access}/{streamId}/{streamType?}` | configured live video stream |
| `GET /live/{access}/{streamId}/hls/{segment}` | generated HLS segment for a validated session |
| `GET /audio/{access}/{streamId}/{streamType?}` | configured live audio stream |
| `GET /vod/{access}/{vodId}` | on-demand video item |
| `GET /series/{access}/{episodeId}` | series episode |

Every action carries `[PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac,
"stream_not_found", "There is no playable stream for this request.")]` and
`allowInactiveSubscription: false`.

`access` accepts either form:

- a 32-character lower-case hex playlist id (`SubscriptionNormalizer.IsPlaylistId`), which ignores
  any `play_token` query value;
- a MAG MAC normalized through `SubscriptionNormalizer.NormalizeMac` (separators and case
  accepted), which requires a `play_token` query value (or legacy `token`) exactly matching the
  stored `Subscription.PlayToken`.

`PublicApiAccessKind.PlaylistIdOrMac = 4` is appended. For this kind only, the guard middleware
reads the route `access` value (fallback `playlistId`/`mac`) into `PublicApiGuardRequest.PlaylistId`
and `play_token`/`token` into `PlayToken`; existing `PlaylistId`/`Mac`/`PlayToken` behavior is
unchanged. `PublicApiAccessResolver` treats a missing/blank access as invalid `auth_failed`, a
32-hex playlist id through the existing playlist lookup (token ignored), a malformed MAC as
invalid `unknown_id`, a missing/blank token as invalid `auth_failed`, and a MAC+token lookup with
no matching row (unknown MAC, old/mismatched token) as `auth_failed`. Invalid/incomplete outcomes
open/advance the P0 suspicious window. Failure rows record the route `access` value as
`subscription_data` — never the `play_token` — and generic descriptions; the guard decision's
resolved client address is reused for endpoint-level failure rows.

Every refusal is the same neutral `404 stream_not_found` envelope with `Cache-Control: no-store`,
including guard denials (expired/blocked/blacklisted/missing UA/throttled/flag), unknown or
invisible targets, forbidden stream types, deferrals and source exhaustion.

## Launch order, visibility, and stream type

Per request: P0 guard (blacklist -> UA -> subscription access/status/flags -> throttle) -> target
and stream-type validation -> visibility in the subscription's effective bouquets -> connection
limit (relay only) -> source/stream. Effective bouquets are the plan's bouquets when a tariff plan is
attached (`SubscriptionDetail.Derived.BouquetIds`), otherwise the stored `BouquetIds`.

`IStreamingRepository.FindVisibleTargetAsync` returns a target only when it is active and present
in at least one effective bouquet: video/audio `Running`, VOD `Active`, episode `Active` under an
`Active` series. Unknown, foreign, inactive, out-of-bouquet or malformed ids answer `unknown_id`.

`streamType` is optional, defaults to `ts`, and accepts `ts`/`hls` case-insensitively. An unknown
value or a value not allowed by effective output formats (plan `OutputMpegTs`/`OutputHls` when a
plan is attached, otherwise stored `OutputFormats`) answers `auth_failed` before any connection.
D22 effective type: OnDemand is TS only (`hls` request falls back to `ts` for raw bytes); Redirect
keeps its original type (`hls` when the first source path ends `.m3u8`, else `ts`); VOD and series
routes have no stream-type segment. Video `Permanent`, `OnlineSeries`, `VodPlaylist` and
`FilePlaylist` map to `RelayDeliveryMode.Generated = 4` and are served through
`IGeneratedStreamService` after the same visibility/plan gate: both `ts` and `hls` are supported
subject to `OutputMpegTs`/`OutputHls` (no fallback for a forbidden type); a Stopped/hidden/foreign
target stays `unknown_id`, and a visible Running target without ready output ends its opened row
and answers neutral `404 stream_unavailable`. `Deferred = 3` stays reserved and is emitted by no
repository path.

## Connection lifecycle, limits, and kinds

`ConnectionStreamKind` appends `Vod = 3`, `Series = 4`, `Timeshift = 5`; `vod`, `series` and
`timeshift` are accepted/returned by `ConnectionLogQueryText` and resolve VOD, episode/series and
video-stream titles in `ConnectionLogRepository.ReadTitlesAsync`. No migration is required: the
column is an unconstrained `smallint` and existing values 1/2 are unchanged. P3c `/timeshift` is the
first producer of `Timeshift` rows (see [stream-archive-timeshift.md](stream-archive-timeshift.md));
registry entries carry the kind so Stop/Teardown/config-disable cancel/end Timeshift rows while
restart/process-exit cancel only live `VideoStream` rows, and reset-all still covers all kinds.

Relay targets open one active row before any bytes: `SubscriptionId`, `StreamKind` (VideoStream,
AudioStream, Vod, Series), `StreamId` (stream/VOD/episode id), `ServerId = MainServer.Id` (single
node local/main only; `PreferredServerId` ignored), `Ip`/`UserAgent`/GeoIP country+ISP snapshot,
`StartedAt`, `EndedAt = null`, `BroadcastPid = current generated stream PID when known (null for
raw P3a paths)`. Effective max is plan-derived
(`Derived.MaxConnections`) when a plan is attached, otherwise stored `MaxConnections`; `null` is
unlimited and a finite ceiling refuses when `current >= max` (`current` counts all live
`ended_at IS NULL` rows of the subscription across every kind).

`RelayConnectionService.TryOpenAsync` runs inside `IUnitOfWork.ExecuteInTransactionAsync`: locks the
subscription row (`SELECT id FROM subscriptions WHERE id = {0} FOR UPDATE`, parameterized), counts
live rows, stages the insert, registers the process-wide `IActiveRelayRegistry` entry with a
cancellation token, and saves before the commit. A commit/save failure unregisters the entry. A
refusal writes no row and no upstream request (`too_many_connections` failure record). Sessions end
through `CompleteAsync`/`RelaySession.DisposeAsync`, which unregister the registry token and stamp
`ended_at` idempotently (`WHERE ended_at IS NULL`) on an independent cleanup path so a client abort
still closes the row. `IActiveRelayRegistry` is a singleton with no persistence (single-node by
design; a crash may leave a live row until reset-all).

## Relay, failover, ActiveSource, stream problems

Video/audio `OnDemand` sources are iterated in stored order through the named `StreamRelay`
`HttpClient` (`AllowAutoRedirect = false`, `UseCookies = false`, no decompression, infinite body
timeout). Each source has a 10-second response-headers timeout (`RelayLimits.SourceResponseTimeout`),
manual redirects are followed up to 3 hops to absolute http/https URIs only, the outbound user agent
is a fixed `FluxyRelay/1.0`, and no client headers (Cookie/Authorization/User-Agent/other) are
forwarded. Only HTTP 200 selects a live/audio source; non-200, invalid redirect, timeout or
exception disposes and tries the next source. No body bytes are sent before a source succeeds.

When a source succeeds the selected source is written to `ActiveSource` only when it differs from
the stored value (best-effort conditional update; failure logged, stream unaffected, not cleared on
normal end). Live responses relay raw bytes until source end/client abort with `Cache-Control:
no-store`, validated upstream `Content-Type` (fallback `application/octet-stream`), no
`Content-Length`/`Accept-Ranges`, and no upstream headers beyond that type. Mid-stream upstream
failure ends the connection without failover or a second HTTP status.

Total exhaustion before bytes ends the connection, records `stream_unavailable` and answers neutral
`404`. Video writes one stream-problem row through `IStreamProblemService.RecordAsync` with the
generic message `No on-demand source answered.` (no source URL/internal text; a failed write is
logged and does not change the refusal). Audio has no stream-problem journal (explicit non-goal) and
logs a structured warning. VOD/episode relays have no stream-problem journal either.

Redirect targets (`VideoStream.Redirect`, `AudioStream.Redirect`, VOD `Redirect`, Episode
`Redirect`) answer `302` to the first configured source when it is an absolute http/https URI
without CR/LF, after guard/visibility/type checks, with `Cache-Control: no-store`. They open no
connection row, consume no slot, skip the limit check, fetch nothing and write no problem row; an
invalid/missing source answers neutral `404` with `stream_unavailable`.

## VOD and series Range streaming

VOD `Relay` and Episode `Relay` serve the single configured source: an absolute http/https URL, or
a local file path resolved exactly like the admin VOD preview (`Path.IsPathRooted` or relative to
`IHostEnvironment.ContentRootPath`). A single client `Range` (`bytes=start-end`, `bytes=start-`,
`bytes=-suffix`) is parsed by `Core/Streaming/Models/ByteRange`; malformed or multiple ranges are
ignored as a full `200`.

Local files: full `200` with `Content-Length` + `Accept-Ranges: bytes`; satisfiable range `206` with
validated `Content-Range: bytes start-end/total`, `Content-Length`, `Accept-Ranges: bytes`; valid
unsatisfiable range `416` with `Content-Range: bytes */total` (connection ended; no failure row);
content type from `RelayContentTypes` extension map (fallback octet-stream).

HTTP sources receive only the canonical parsed `Range` value (never raw client headers), follow the
same bounded manual redirect policy, and accept upstream `200`, `206` or `416`:

- upstream `200` after a Range request is served as full `200` (never fabricated `206`);
- upstream `206` requires a valid `Content-Range` (`start <= end < total`) and matching
  `Content-Length`; status and validated range/length/type headers are forwarded;
- upstream `416` passes `416` when its `Content-Range: bytes */total` is valid, otherwise it is a
  source failure;
- every other status or invalid header fails the source before bytes (`stream_unavailable`, neutral
  `404`).

All Range deliveries carry validated `Content-Type`, `Content-Length` when known, `Content-Range` on
206/416, `Accept-Ranges: bytes` on 200/206, `Cache-Control: no-store` and never
`Content-Disposition`. Mid-stream failures end the connection and abort the response without a
second status.

## Reset-all active connections

| Route | Gate | Response |
| --- | --- | --- |
| `POST admin/subscriptions/{id:guid}/reset-connections` | CSRF + `Permission.EditSubscriptions` | `200 { code: "connections_reset", message, resetCount }`, no-store |
| `POST reseller/subscriptions/{id:guid}/reset-connections` | CSRF + class `ResellerOnly`, row `ResellerId == subject` | same, `404 subscription_not_found` for foreign/missing |
| `POST client/subscriptions/{id:guid}/reset-connections` | CSRF + class `ClientOnly`, row `UserId == subject` | same, `404 subscription_not_found` for foreign/missing |

`SubscriptionConnectionResetService.ResetAsync` checks existence/ownership, then inside
`IUnitOfWork.ExecuteInTransactionAsync` locks the subscription row (the same lock connection opens
take), runs `EndAllLiveForSubscriptionAsync` (immediate `ended_at = now` where `ended_at IS NULL`,
all kinds), returns that update's actual affected-row count as `resetCount`, and cancels every
in-process registry entry for the subscription before commit. Rows without a live relay are
stamped and counted too; a relay cleanup that ended a row before the update only lowers that
count, and the predicate makes the cleanup idempotent; repeated reset is idempotent
(`resetCount: 0`). The response message is `1 active connection was reset.` / `N active
connections were reset.`. No new permission, no migration. Per-connection kill remains out of scope:
`client/connection-logs/{id}/kill` stays a `405 method_not_allowed` fence. The frontend reset
actions live on subscription rows and live connection-log rows (admin gated on `editSubscriptions`,
reseller/client role-only) with a confirmation and count toast.

## Security, no-store, and no leaks

Client input is limited to route ids, access credential, optional stream type, `play_token`, and
`Range`. No client URL/header is forwarded upstream; upstream redirects are manual/bounded/http(s).
Response headers are selectively validated/forwarded (`Content-Type`, `Content-Length`,
`Content-Range`, `Accept-Ranges`); no upstream `Set-Cookie`, arbitrary `Location`, or exception text
reaches the client. Local paths come only from admin-configured sources. Every stream, redirect,
404, 416 and reset response carries `Cache-Control: no-store`; there is no stream cache.
`ActiveSource` is admin metadata and no source URL is returned except an intended redirect
`Location`. Failure descriptions are generic; logs carry ids/reasons, not tokens or sources.

## P3b generated HTTP serving (see stream-relay-permanent.md)

For the four generated video kinds `StreamRelayService` delegates to `GeneratedStreamService`:

- `/live/{access}/{streamId}/ts` opens one connection row, waits `OutputReadyTimeoutSeconds` for a
  complete listed segment, then streams live MPEG-TS assembled from the HLS segments (chunked, no
  Content-Length, no `Accept-Ranges`, Range ignored, no-store) and ends on abort/reset/stop/process
  exit.
- `/live/{access}/{streamId}/hls` opens one row and registers an HLS session, answering an internal
  relative `302` with `session=<connectionId>` appended while preserving the existing access query
  (`play_token`/`token`). Sessionized playlist reloads and the guarded
  `/live/{access}/{streamId}/hls/{segment}` route validate/touch that same row (never a second
  slot), rewrite safe `seg_NNNNNN.ts` links, enforce strict regex/path containment and answer
  no-store; missing/expired sessions and segments are neutral 404 without failure-row amplification.
  `HlsSessionSweeper` ends idle/cancelled sessions and completes rows idempotently; reset-all and
  stop/process exit cancel sessions and end rows. Generated rows carry `BroadcastPid`.

## Layering and verification

Core under `Fluxy.Core/Streaming/` (`Models`, `Enums`, `Outcomes`, `Interfaces`, `Options`, `Utils`,
`Repositories`) plus additive `PublicAccess`/`Requests`/`Subscriptions` changes; P3c adds
`Fluxy.Core/Archive/` (models, enums, repository, `ITimeshiftService`, limits/date parser);
Application services under `Fluxy.Application/Streaming/Services/` (`ActiveRelayRegistry`,
`RelayConnectionService`, `StreamRelaySources`, `StreamRelayService`, `GeneratedStreamService`,
`StreamOutputStore`, `HlsSessionRegistry`, `HlsSessionSweeper`, `StreamProcessSpecBuilder`,
`StreamProcessSupervisor`, `LocalStreamProcessRunner`, `TranscodeJobCoordinator`,
`TranscodeSourceAcquirer`, `TranscodeJobExecutor`, `NullArchiveRecordingHook` test-only,
`SubscriptionConnectionResetService`) and `Fluxy.Application/Archive/` (`ArchiveRecordingHook`,
`ArchiveRecorderSupervisor`, `ArchiveRecordingComposer`, `ArchiveOutputStore`,
`ArchiveBucketPolicy`, `ArchiveRecordingHostedService`, `ArchiveRetentionService`,
`ArchiveRetentionSweeper`, `TimeshiftService`, `TimeshiftArchiveBody`) wired in
`ServiceCollectionExtensions`; DataAccess `StreamingRepository`, `ConnectionLogRepository`,
`EpgDataRepository`, `ArchiveRecordingRepository`/entity/configuration additions; API
`StreamRelayController`, `TimeshiftController`, reset actions, `ResetSubscriptionConnectionsResponse`.

P3a added no migration; P3b adds `AddVideoStreamProcessPid` (nullable `video_streams.process_pid`);
P3c adds exactly one `AddArchiveRecordings` (`archive_recordings` + nullable
`video_streams.archive_recorder_pid`). `ConnectionStreamKind` and
`ApiRequestFailureReason.StreamUnavailable = 13` are append-only smallint values and
`subscriptions.play_token` plus the existing `connection_logs` columns already exist. `dotnet ef
migrations has-pending-model-changes --project Fluxy.DataAccess` reports no changes. Unit and
integration suites cover dual access, guard refusals, visibility/type gates,
relay/failover, ActiveSource, stream problems, Range 200/206/416, redirects, atomic limits and
concurrent starts, reset ownership/cancellation/idempotence, connection-log kinds/titles,
no-store and no-leak rules, plus the P3b generated TS/HLS, session, lifecycle and reconciliation
suites and the P3c archive/timeshift suites.


## P4 play_token rotation

Portal `create_link` mints a new 64-hex CSPRNG token into `Subscription.PlayToken` with one
atomic `UPDATE` (`ISubscriptionRepository.SetPlayTokenAsync`, last-wins). The existing MAC +
`play_token` checks on `/live`/`/audio`/`/vod`/`/series` (and P3c `/timeshift`) therefore accept
only the final stored token; earlier links fail immediately with the neutral `404 stream_not_found`.
Playlist-id links without a token are unaffected, and `create_link` opens no connection or
connection-limit accounting.
