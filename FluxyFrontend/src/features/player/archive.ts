import type { PlayerApiProgramme, PlayerArchiveSelection } from './types'
import { apiUrl } from '../../utils/url'

/** Client playback window cap; the P3c endpoint accepts 1..10080. */
export const MAX_ARCHIVE_WINDOW_MINUTES = 60

/** The three window lengths the archive form offers. */
export const ARCHIVE_WINDOW_DURATIONS = [15, 30, 60] as const

/** Media type of the client-generated Blob VOD manifest. */
export const ARCHIVE_MANIFEST_MIME_TYPE = 'application/vnd.apple.mpegurl'

/** The validation failure of an archive window, or null when the window is playable. */
export type ArchiveWindowProblem =
  | 'invalidStart'
  | 'duration'
  | 'startFuture'
  | 'endFuture'
  | null

/** Result of validating a custom or programme-derived archive window. */
export interface ArchiveWindowValidation {
  valid: boolean
  problem: ArchiveWindowProblem
}

/** Clamps a window length to a whole number of minutes in 1..60. */
export const clampArchiveDuration = (minutes: number): number => {
  if (!Number.isFinite(minutes)) return 1
  return Math.min(MAX_ARCHIVE_WINDOW_MINUTES, Math.max(1, Math.round(minutes)))
}

/**
 * Duration of the archive window for a past EPG programme: its own length rounded up to
 * whole minutes, clamped to 1..60, and also capped by the whole minutes elapsed since its
 * start at `nowMs` so a just-ended fractional-minute programme never offers a window whose
 * end would still be in the future. A longer programme plays a 60-minute window from its
 * start and offers the custom picker for another point.
 */
export const programmeWindowDuration = (
  programme: Pick<PlayerApiProgramme, 'start_date' | 'end_date'>,
  nowMs: number = Date.now(),
): number => {
  const start = Date.parse(programme.start_date)
  const end = Date.parse(programme.end_date)

  if (!Number.isFinite(start) || !Number.isFinite(end) || end <= start) return 1

  const requested = Math.ceil((end - start) / 60_000)
  const elapsedWholeMinutes = Math.floor((nowMs - start) / 60_000)

  return clampArchiveDuration(Math.min(requested, elapsedWholeMinutes))
}

/**
 * The archive selection that may be shown or played for the current stage, or null when
 * there is no stream, the subscription is blocked, or the selection belongs to another
 * stream.
 */
export const activeArchiveSelection = (
  selection: PlayerArchiveSelection | null,
  selectedStreamId: string | null,
  contentBlocked: boolean,
): PlayerArchiveSelection | null => {
  if (!selection || !selectedStreamId || contentBlocked) return null
  return selection.streamId === selectedStreamId ? selection : null
}

/** Parses a start instant from an ISO string or epoch milliseconds, or null when invalid. */
export const parseArchiveStart = (value: string | number): number | null => {
  const ms = typeof value === 'number' ? value : Date.parse(value)

  return Number.isFinite(ms) ? ms : null
}

/**
 * Validates an archive window: the start must parse, the duration must be a whole number in
 * 1..60, both start and end must be in the past (`start < now`, `start + duration <= now`).
 */
export const validateArchiveWindow = (
  start: string | number,
  durationMinutes: number,
  nowMs: number,
): ArchiveWindowValidation => {
  const startMs = parseArchiveStart(start)

  if (startMs === null) return { valid: false, problem: 'invalidStart' }

  if (
    !Number.isInteger(durationMinutes) ||
    durationMinutes < 1 ||
    durationMinutes > MAX_ARCHIVE_WINDOW_MINUTES
  ) {
    return { valid: false, problem: 'duration' }
  }

  if (startMs >= nowMs) return { valid: false, problem: 'startFuture' }
  if (startMs + durationMinutes * 60_000 > nowMs) return { valid: false, problem: 'endFuture' }

  return { valid: true, problem: null }
}

/**
 * The absolute same-origin P3c `/timeshift` segment address for one window.
 *
 * The ISO instant is normalized to UTC (`toISOString`) and URL-encoded; P3c's strict parser
 * accepts the fractional `Z` form after the framework decodes the path segment once.
 */
export const buildTimeshiftSegmentUrl = (
  playlistId: string,
  streamId: string,
  startDateIso: string,
  durationMinutes: number,
  origin: string,
): string => {
  if (
    !Number.isInteger(durationMinutes) ||
    durationMinutes < 1 ||
    durationMinutes > MAX_ARCHIVE_WINDOW_MINUTES
  ) {
    throw new RangeError('durationMinutes must be an integer between 1 and 60.')
  }

  const startMs = parseArchiveStart(startDateIso)

  if (startMs === null) {
    throw new RangeError('startDateIso must be a valid ISO-8601 instant.')
  }

  const utcIso = new Date(startMs).toISOString()
  const path =
    `/timeshift/${encodeURIComponent(playlistId)}/${encodeURIComponent(streamId)}` +
    `/${durationMinutes}/${encodeURIComponent(utcIso)}`

  return new URL(apiUrl(path), origin).toString()
}

/**
 * The exact Blob VOD HLS manifest text for one MPEG-TS archive window: one segment whose
 * URL is the absolute P3c timeshift address, `EXTINF` equal to the window duration and
 * `TARGETDURATION` its ceiling.
 */
export const buildArchiveManifest = (
  segmentUrl: string,
  durationMinutes: number,
): string => {
  if (
    !Number.isInteger(durationMinutes) ||
    durationMinutes < 1 ||
    durationMinutes > MAX_ARCHIVE_WINDOW_MINUTES
  ) {
    throw new RangeError('durationMinutes must be an integer between 1 and 60.')
  }

  const durationSeconds = durationMinutes * 60

  return [
    '#EXTM3U',
    '#EXT-X-VERSION:3',
    `#EXT-X-TARGETDURATION:${Math.ceil(durationSeconds)}`,
    '#EXT-X-MEDIA-SEQUENCE:0',
    '#EXT-X-PLAYLIST-TYPE:VOD',
    `#EXTINF:${durationSeconds.toFixed(3)},`,
    segmentUrl,
    '#EXT-X-ENDLIST',
    '',
  ].join('\n')
}

/** The tiny object-URL surface the archive blob lease needs. */
export interface ArchiveBlobFactory {
  create(manifest: string): string
  revoke(url: string): void
}

/** One acquired Blob URL and its idempotent release. */
export interface ArchiveBlobLease {
  url: string
  release(): void
}

/** Browser object-URL factory; touches `URL`/`Blob` only when invoked inside an effect. */
export const browserArchiveBlobFactory: ArchiveBlobFactory = {
  create: (manifest) =>
    URL.createObjectURL(new Blob([manifest], { type: ARCHIVE_MANIFEST_MIME_TYPE })),
  revoke: (url) => URL.revokeObjectURL(url),
}

/**
 * Creates one Blob URL for a manifest and returns a lease whose `release` revokes exactly
 * once. Rebuilding a window releases the previous lease; releasing twice is a no-op.
 */
export const acquireArchiveBlob = (
  manifest: string,
  factory: ArchiveBlobFactory = browserArchiveBlobFactory,
): ArchiveBlobLease => {
  const url = factory.create(manifest)
  let released = false

  return {
    url,
    release: () => {
      if (released) return
      released = true
      factory.revoke(url)
    },
  }
}
