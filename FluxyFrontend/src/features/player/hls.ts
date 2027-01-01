import { apiUrl } from '../../utils/url'

/**
 * The same-origin live HLS entry address for one stream: P3b's `/live/.../hls` route opens
 * one HLS session and answers an internal 302 to the sessionized playlist URL.
 */
export const buildLiveHlsEntryUrl = (playlistId: string, streamId: string): string =>
  apiUrl(`/live/${encodeURIComponent(playlistId)}/${encodeURIComponent(streamId)}/hls`)

/**
 * Whether a followed response URL is a sessionized playlist URL on this same origin.
 *
 * The entry route redirects to the same path carrying `?session=<connectionId>`; accepting
 * anything else would either leak another origin or start hls.js without a session, which
 * would open a new connection row on every playlist reload.
 */
export const isSessionizedHlsUrl = (
  finalUrl: string,
  entryUrl: string,
  origin: string,
): boolean => {
  try {
    const base = new URL(origin)
    const entry = new URL(entryUrl, base)
    const final = new URL(finalUrl, base)

    if (final.origin !== base.origin) return false
    if (final.pathname !== entry.pathname) return false
    if (!final.searchParams.get('session')) return false
    return final.href !== entry.href
  } catch {
    return false
  }
}

/**
 * The playlist URL hls.js loads: the same path with a trailing slash before the query so
 * relative segment URIs (`seg_000001.ts?session=...`, as P3b rewrites them) resolve under
 * `/live/.../hls/` instead of the sibling `/live/.../seg_000001.ts`. The trailing slash is
 * accepted by the same route and keeps the one session query.
 */
export const normalizePlaylistBaseUrl = (finalUrl: string, origin?: string): string => {
  const parsed = new URL(finalUrl, origin)

  if (!parsed.pathname.endsWith('/')) parsed.pathname = `${parsed.pathname}/`

  return parsed.toString()
}

/** The outcome of the preflight GET of the HLS entry URL. */
export type LiveSourceResult =
  | { sourceUrl: string; errorKey: null }
  | { sourceUrl: null; errorKey: 'player.errors.playbackUnavailable' }

/** Turns the preflight response status and final URL into a sessionized source or an error. */
export const resolveSessionizedSource = (
  entryUrl: string,
  responseUrl: string,
  ok: boolean,
  origin: string,
): LiveSourceResult => {
  if (!ok || !isSessionizedHlsUrl(responseUrl, entryUrl, origin)) {
    return { sourceUrl: null, errorKey: 'player.errors.playbackUnavailable' }
  }

  return { sourceUrl: normalizePlaylistBaseUrl(responseUrl, origin), errorKey: null }
}

/** Categories of playback failure the player maps to safe localized messages. */
export type PlaybackFailureKind =
  | 'preflight'
  | 'unsupported'
  | 'hlsNetwork'
  | 'hlsMedia'
  | 'hlsOther'

export type PlaybackMode = 'live' | 'archive'

/**
 * Safe locale key for a playback failure; raw URLs, server sentences and HLS details never
 * reach the screen.
 */
export const playbackErrorKey = (
  kind: PlaybackFailureKind,
  mode: PlaybackMode = 'live',
): string => {
  if (kind === 'unsupported') return 'player.unsupported'

  if (kind === 'preflight') {
    return mode === 'archive' ? 'player.archive.unavailable' : 'player.errors.playbackUnavailable'
  }

  if (mode === 'archive') {
    return kind === 'hlsNetwork' ? 'player.archive.unavailable' : 'player.errors.playbackFailed'
  }

  return 'player.errors.playbackFailed'
}
