import type { PlayerApiVideoStream } from './types'

/** One stream resolved for the current playlist and selected stream id. */
export interface PlayerResolvedStreamSnapshot {
  playlistId: string
  streamId: string
  stream: PlayerApiVideoStream
}

/** Keeps a snapshot only while it still belongs to the selected playlist and stream. */
export const retainResolvedStream = (
  snapshot: PlayerResolvedStreamSnapshot | null,
  playlistId: string | null,
  streamId: string | null,
): PlayerResolvedStreamSnapshot | null => {
  if (!snapshot || !playlistId || !streamId) return null
  return snapshot.playlistId === playlistId && snapshot.streamId === streamId ? snapshot : null
}

/** Builds a snapshot only when the resolved stream matches the selected stream id. */
export const makeResolvedStreamSnapshot = (
  playlistId: string | null,
  streamId: string | null,
  stream: PlayerApiVideoStream | null,
): PlayerResolvedStreamSnapshot | null =>
  playlistId && streamId && stream && stream.id === streamId
    ? { playlistId, streamId, stream }
    : null

/**
 * Whether the page still needs the cross-page deep-link search.
 *
 * Search is only for an initially unresolved deep-linked stream: once a snapshot exists
 * (including one resolved from the current channel page or a previous search), paging the
 * channel list must not re-enable it or replace the playing stream.
 */
export const shouldSearchDeepLink = ({
  contentEnabled,
  playlistId,
  streamId,
  snapshot,
  foundInChannels,
}: {
  contentEnabled: boolean
  playlistId: string | null
  streamId: string | null
  snapshot: PlayerResolvedStreamSnapshot | null
  foundInChannels: PlayerApiVideoStream | null
}): boolean => {
  if (!contentEnabled || !playlistId || !streamId) return false
  if (retainResolvedStream(snapshot, playlistId, streamId)) return false
  if (foundInChannels && foundInChannels.id === streamId) return false
  return true
}

/**
 * The stream the stage must keep playing: fresh channel-row data when the current page
 * carries it, otherwise the retained snapshot while a page is pending or lacks it, otherwise
 * an unresolved deep-search result. A channel page change therefore never drops a resolved
 * stream before the next page answers.
 */
export const selectResolvedStream = ({
  contentEnabled,
  playlistId,
  streamId,
  foundInChannels,
  snapshot,
  deepResult,
}: {
  contentEnabled: boolean
  playlistId: string | null
  streamId: string | null
  foundInChannels: PlayerApiVideoStream | null
  snapshot: PlayerResolvedStreamSnapshot | null
  deepResult: PlayerApiVideoStream | null
}): PlayerApiVideoStream | null => {
  if (!contentEnabled || !playlistId || !streamId) return null
  if (foundInChannels && foundInChannels.id === streamId) return foundInChannels

  const matched = retainResolvedStream(snapshot, playlistId, streamId)
  if (matched) return matched.stream

  if (deepResult && deepResult.id === streamId) return deepResult
  return null
}
