import { apiGet } from '../../utils/http'
import type { Role } from '../../types'
import type {
  PlayerApiBaseInfo,
  PlayerApiCategory,
  PlayerApiPage,
  PlayerApiProgramme,
  PlayerApiVideoStream,
  PlayerRawSubscription,
  PlayerSubscription,
  PlayerSubscriptionList,
} from './types'
import { roleSubscriptionBasePath } from './roleScope'
import { mapSubscriptionPage, toPlayerSubscription } from './subscriptionPicker'

/** Bounded catalog page sizes the player requests from the Player API. */
export const PLAYER_CATEGORY_PAGE_SIZE = 200
export const PLAYER_STREAM_PAGE_SIZE = 50
export const PLAYER_STREAM_SEARCH_PAGE_SIZE = 200
export const PLAYER_PICKER_PAGE_SIZE = 20

/** Raw role list envelope before the picker mapping strips it to the player shape. */
interface PlayerRawSubscriptionList {
  items: PlayerRawSubscription[]
  total: number
  page: number
  pageSize: number
}

/** The Player API base info: `GET /player_api/{playlistId}`. */
export const getPlayerBaseInfo = (
  playlistId: string,
  signal?: AbortSignal,
): Promise<PlayerApiBaseInfo> =>
  apiGet<PlayerApiBaseInfo>(`/player_api/${encodeURIComponent(playlistId)}`, signal)

/** One page of video categories: `GET /player_api/{playlistId}/video_categories`. */
export const getPlayerVideoCategories = (
  playlistId: string,
  {
    page,
    limit,
    signal,
  }: { page: number; limit: number; signal?: AbortSignal },
): Promise<PlayerApiPage<PlayerApiCategory>> => {
  const query = new URLSearchParams({ page: String(page), limit: String(limit) })

  return apiGet<PlayerApiPage<PlayerApiCategory>>(
    `/player_api/${encodeURIComponent(playlistId)}/video_categories?${query.toString()}`,
    signal,
  )
}

/**
 * One page of visible running video streams, optionally filtered by category:
 * `GET /player_api/{playlistId}/video_streams` or
 * `GET /player_api/{playlistId}/video_streams/{categoryId}`.
 */
export const getPlayerVideoStreams = (
  playlistId: string,
  {
    categoryId,
    page,
    limit,
    signal,
  }: {
    categoryId?: string | null
    page: number
    limit: number
    signal?: AbortSignal
  },
): Promise<PlayerApiPage<PlayerApiVideoStream>> => {
  const query = new URLSearchParams({ page: String(page), limit: String(limit) })
  const base = `/player_api/${encodeURIComponent(playlistId)}/video_streams`
  const path = categoryId
    ? `${base}/${encodeURIComponent(categoryId)}?${query.toString()}`
    : `${base}?${query.toString()}`

  return apiGet<PlayerApiPage<PlayerApiVideoStream>>(path, signal)
}

/** The full programme guide of one visible running stream. */
export const getPlayerEpg = (
  playlistId: string,
  streamId: string,
  signal?: AbortSignal,
): Promise<PlayerApiProgramme[]> =>
  apiGet<PlayerApiProgramme[]>(
    `/player_api/${encodeURIComponent(playlistId)}/epg/${encodeURIComponent(streamId)}`,
    signal,
  )

/**
 * One role-scoped page of subscriptions for the picker: admin can search any subscription,
 * reseller and client read only their own rows through their own endpoints.
 */
export const getPlayerSubscriptions = async (
  role: Role,
  {
    page,
    pageSize,
    search,
    signal,
  }: {
    page: number
    pageSize: number
    search?: string
    signal?: AbortSignal
  },
): Promise<PlayerSubscriptionList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy: 'createdAt',
    sortOrder: 'desc',
  })
  const term = search?.trim()

  if (term) query.set('search', term)

  const response = await apiGet<PlayerRawSubscriptionList>(
    `${roleSubscriptionBasePath(role)}?${query.toString()}`,
    signal,
  )

  return mapSubscriptionPage(response)
}

/** One role-scoped subscription in full, mapped to the picker shape. */
export const getPlayerSubscriptionDetail = async (
  role: Role,
  id: string,
  signal?: AbortSignal,
): Promise<PlayerSubscription> => {
  const response = await apiGet<PlayerRawSubscription>(
    `${roleSubscriptionBasePath(role)}/${encodeURIComponent(id)}`,
    signal,
  )

  return toPlayerSubscription(response)
}
