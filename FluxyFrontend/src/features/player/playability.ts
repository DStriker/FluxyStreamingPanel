import type { PlayerApiVideoStream } from './types'

/** Localized reason a stream cannot be played live in this HLS-first player. */
export type LiveUnavailableReasonKey =
  | 'player.unavailable.ondemand'
  | 'player.unavailable.redirect'
  | 'player.unavailable.noHls'
  | 'player.unavailable.generic'

/** Localized reason an archive control is unavailable before playback. */
export type ArchiveUnavailableReasonKey =
  | 'player.archive.noArchive'
  | 'player.archive.noTs'
  | 'player.archive.browser'
  | 'player.archive.checking'

/** Whether the backend classified the stream as playable in this HLS-first player. */
export const isLivePlayable = (
  stream: Pick<PlayerApiVideoStream, 'hls_capable'>,
): boolean => stream.hls_capable === true

/**
 * Why a stream is listed as not playable, or null when `hls_capable` is true.
 *
 * The backend is authoritative: playability is never inferred from a source address or from
 * the output-format list alone. The stream type only chooses the sentence.
 */
export const liveUnavailableReasonKey = (
  stream: Pick<PlayerApiVideoStream, 'stream_type' | 'hls_capable'>,
): LiveUnavailableReasonKey | null => {
  if (isLivePlayable(stream)) return null

  switch (stream.stream_type) {
    case 'ondemand':
      return 'player.unavailable.ondemand'
    case 'redirect':
      return 'player.unavailable.redirect'
    case 'permanent':
    case 'onlineseries':
    case 'vodplaylist':
    case 'fileplaylist':
      return 'player.unavailable.noHls'
    default:
      return 'player.unavailable.generic'
  }
}

/**
 * Whether archive playback can be offered for a stream, and the reason when it cannot.
 *
 * Archive needs kept recordings, the MPEG-TS output format P3c `/timeshift` serves, and a
 * browser hls.js can run in. It is independent of live `hls_capable`: a TS-only permanent
 * stream cannot play live here but its archived TS can be wrapped in an HLS VOD manifest.
 */
export const archiveAvailability = (
  stream: Pick<PlayerApiVideoStream, 'has_archive' | 'archive_days'>,
  allowedOutputFormats: readonly string[],
  hlsSupported: boolean | null,
): { available: boolean; reasonKey: ArchiveUnavailableReasonKey | null } => {
  if (!stream.has_archive || stream.archive_days <= 0) {
    return { available: false, reasonKey: 'player.archive.noArchive' }
  }

  if (!allowedOutputFormats.includes('ts')) {
    return { available: false, reasonKey: 'player.archive.noTs' }
  }

  if (hlsSupported === null) {
    return { available: false, reasonKey: 'player.archive.checking' }
  }

  if (!hlsSupported) {
    return { available: false, reasonKey: 'player.archive.browser' }
  }

  return { available: true, reasonKey: null }
}
