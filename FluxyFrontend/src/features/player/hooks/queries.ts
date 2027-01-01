import { useQuery } from '@tanstack/react-query'
import type { Role } from '../../../types'
import { detailId } from '../../../utils/detailId'
import {
  getPlayerBaseInfo,
  getPlayerEpg,
  getPlayerSubscriptionDetail,
  getPlayerSubscriptions,
  getPlayerVideoCategories,
  getPlayerVideoStreams,
  PLAYER_CATEGORY_PAGE_SIZE,
  PLAYER_STREAM_SEARCH_PAGE_SIZE,
} from '../api'
import type { PlayerApiVideoStream } from '../types'
import { streamSearchPageCount } from '../urlState'

/**
 * The player's reads, each keyed by its whole parameter set and passing React Query's
 * AbortSignal through to `apiGet`. No component fetches in an effect; effects are limited to
 * the HLS lifecycle, the clock tick and URL selection synchronisation.
 */

/** One page of role-scoped subscriptions for the picker. */
export const usePlayerSubscriptions = (
  role: Role,
  params: { page: number; pageSize: number; search: string },
) =>
  useQuery({
    queryKey: ['player', 'subscriptions', role, params],
    queryFn: ({ signal }) => getPlayerSubscriptions(role, { ...params, signal }),
  })

/** One role-scoped subscription in full, disabled while no id is present. */
export const usePlayerSubscriptionDetail = (role: Role, id: string | undefined) =>
  useQuery({
    queryKey: ['player', 'subscription', role, id],
    queryFn: ({ signal }) => getPlayerSubscriptionDetail(role, detailId(id), signal),
    enabled: id !== undefined,
  })

/** The public Player API base info for the selected playlist id. */
export const usePlayerBaseInfo = (playlistId: string | undefined) =>
  useQuery({
    queryKey: ['player', 'base', playlistId],
    queryFn: ({ signal }) => getPlayerBaseInfo(detailId(playlistId), signal),
    enabled: playlistId !== undefined,
  })

/** The bounded video-category catalogue (page 1, max limit 200). */
export const usePlayerVideoCategories = (
  playlistId: string | undefined,
  enabled: boolean,
) =>
  useQuery({
    queryKey: ['player', 'categories', playlistId],
    queryFn: ({ signal }) =>
      getPlayerVideoCategories(detailId(playlistId), {
        page: 1,
        limit: PLAYER_CATEGORY_PAGE_SIZE,
        signal,
      }),
    enabled: enabled && playlistId !== undefined,
  })

/** One local channel page, optionally filtered by a Player API category id. */
export const usePlayerVideoStreams = (
  playlistId: string | undefined,
  params: { categoryId: string | null; page: number; limit: number },
  enabled: boolean,
) =>
  useQuery({
    queryKey: ['player', 'streams', playlistId, params],
    queryFn: ({ signal }) =>
      getPlayerVideoStreams(detailId(playlistId), {
        categoryId: params.categoryId,
        page: params.page,
        limit: params.limit,
        signal,
      }),
    enabled: enabled && playlistId !== undefined,
  })

/**
 * Locates a deep-linked stream across the selected subscription's Player API pages (limit
 * 200 each) and returns it, or null when no page holds it. The loop stays inside the query
 * function, so every request carries the query's AbortSignal and no effect fetches.
 */
export const usePlayerStreamSearch = (
  playlistId: string | undefined,
  streamId: string | null,
  enabled: boolean,
) =>
  useQuery({
    queryKey: ['player', 'streamSearch', playlistId, streamId],
    queryFn: async ({ signal }): Promise<PlayerApiVideoStream | null> => {
      const playlist = detailId(playlistId)
      let pages = 1

      for (let current = 1; current <= pages; current += 1) {
        const response = await getPlayerVideoStreams(playlist, {
          page: current,
          limit: PLAYER_STREAM_SEARCH_PAGE_SIZE,
          signal,
        })
        const match = response.items.find((item) => item.id === streamId)

        if (match) return match

        pages = streamSearchPageCount(response.total, PLAYER_STREAM_SEARCH_PAGE_SIZE)
      }

      return null
    },
    enabled: enabled && playlistId !== undefined && streamId !== null,
  })

/** The full EPG for the selected stream, once per selection. */
export const usePlayerEpg = (
  playlistId: string | undefined,
  streamId: string | undefined,
  enabled: boolean,
) =>
  useQuery({
    queryKey: ['player', 'epg', playlistId, streamId],
    queryFn: ({ signal }) => getPlayerEpg(detailId(playlistId), detailId(streamId), signal),
    enabled: enabled && playlistId !== undefined && streamId !== undefined,
  })
