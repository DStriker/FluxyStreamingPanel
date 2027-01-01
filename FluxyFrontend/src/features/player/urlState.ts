import type { PlayerApiVideoStream, PlayerSubscription } from './types'

/** One validated piece of player state carried in the address. */
export interface PlayerUrlState {
  subscriptionId: string | null
  categoryId: string | null
  streamId: string | null
}

const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** Whether a value is a well-formed UUID; the address is never trusted for anything else. */
export const isUuid = (value: string | null | undefined): value is string =>
  typeof value === 'string' && UUID_PATTERN.test(value)

/**
 * Canonical lowercase UUID form for every accepted address/selection value.
 *
 * The backend ids are lowercase strings, so preservable uppercase URL input would fail
 * strict local comparisons, `Select` option values and deep-link lookups. Accepted values
 * are therefore lowercased at every parse, write and selection boundary.
 */
export const canonicalUuid = (value: string | null | undefined): string | null =>
  isUuid(value) ? value.toLowerCase() : null

/**
 * Reads the three player parameters, dropping malformed values and canonicalising accepted
 * UUIDs to lowercase.
 *
 * `categoryId=*` is the same "all categories" state as an absent key. A `playlistId`
 * parameter is ignored on purpose: the playlist id is derived only from the role-scoped
 * subscription row/detail.
 */
export const parsePlayerUrlState = (params: URLSearchParams): PlayerUrlState => {
  const subscriptionId = params.get('subscriptionId')
  const categoryId = params.get('categoryId')
  const streamId = params.get('streamId')

  return {
    subscriptionId: canonicalUuid(subscriptionId),
    categoryId:
      categoryId && categoryId !== '*' ? canonicalUuid(categoryId) : null,
    streamId: canonicalUuid(streamId),
  }
}

/**
 * Whether the raw address carries any malformed player value or a non-canonical accepted
 * UUID that should be rewritten (or a hand-edited playlist id that must be removed).
 */
export const needsPlayerUrlNormalization = (params: URLSearchParams): boolean => {
  const subscriptionId = params.get('subscriptionId')
  const categoryId = params.get('categoryId')
  const streamId = params.get('streamId')

  return (
    params.get('playlistId') !== null ||
    (subscriptionId !== null &&
      (canonicalUuid(subscriptionId) === null || canonicalUuid(subscriptionId) !== subscriptionId)) ||
    (categoryId !== null &&
      categoryId !== '*' &&
      (canonicalUuid(categoryId) === null || canonicalUuid(categoryId) !== categoryId)) ||
    (streamId !== null &&
      (canonicalUuid(streamId) === null || canonicalUuid(streamId) !== streamId))
  )
}

const setOrDelete = (params: URLSearchParams, key: string, value: string | null) => {
  if (value) params.set(key, value)
  else params.delete(key)
}

/**
 * Writes the three validated parameters, dropping invalid values and never writing a
 * playlist id (a hand-edited one is removed).
 */
export const writePlayerUrlState = (
  params: URLSearchParams,
  state: PlayerUrlState,
): URLSearchParams => {
  const next = new URLSearchParams(params)

  next.delete('playlistId')
  setOrDelete(next, 'subscriptionId', canonicalUuid(state.subscriptionId))
  setOrDelete(next, 'categoryId', canonicalUuid(state.categoryId))
  setOrDelete(next, 'streamId', canonicalUuid(state.streamId))

  return next
}

/** Switching subscription clears category, stream and (in component state) archive. */
export const switchSubscriptionParams = (
  params: URLSearchParams,
  subscriptionId: string,
): URLSearchParams =>
  writePlayerUrlState(params, {
    subscriptionId: canonicalUuid(subscriptionId),
    categoryId: null,
    streamId: null,
  })

/** Selecting a category clears the selected stream so the new page can auto-select one. */
export const selectCategoryParams = (
  params: URLSearchParams,
  categoryId: string | null,
): URLSearchParams => {
  const current = parsePlayerUrlState(params)

  return writePlayerUrlState(params, {
    subscriptionId: current.subscriptionId,
    categoryId: canonicalUuid(categoryId),
    streamId: null,
  })
}

/** Selecting a channel writes only the stream id, keeping subscription and category. */
export const selectStreamParams = (
  params: URLSearchParams,
  streamId: string | null,
): URLSearchParams => {
  const current = parsePlayerUrlState(params)

  return writePlayerUrlState(params, {
    subscriptionId: current.subscriptionId,
    categoryId: current.categoryId,
    streamId: canonicalUuid(streamId),
  })
}

/** The first role-scoped subscription that carries a playlist id, or null. */
export const firstPlaylistCapableSubscription = (
  subscriptions: readonly PlayerSubscription[],
): PlayerSubscription | null =>
  subscriptions.find(
    (subscription) =>
      typeof subscription.playlistId === 'string' && subscription.playlistId.trim().length > 0,
  ) ?? null

/**
 * The channel auto-selected after subscription/category load: the first HLS-playable row
 * when there is one, otherwise the first listed channel (shown as unavailable rather than
 * silently picking something else).
 */
export const firstChannelSelection = (
  streams: readonly PlayerApiVideoStream[],
): PlayerApiVideoStream | null =>
  streams.find((stream) => stream.hls_capable === true) ?? streams[0] ?? null

/** Number of Player API pages the deep-linked-stream search visits for a total and limit. */
export const streamSearchPageCount = (total: number, limit: number): number => {
  if (!Number.isFinite(total) || total <= 0 || !Number.isFinite(limit) || limit <= 0) return 0
  return Math.ceil(total / limit)
}
