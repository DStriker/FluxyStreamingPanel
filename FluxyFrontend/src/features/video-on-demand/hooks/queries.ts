import { useQuery } from '@tanstack/react-query'
import {
  ALL_VIDEO_ON_DEMAND_PAGE_SIZE,
  getClientVideoOnDemand,
  getResellerVideoOnDemand,
  getVideoOnDemand,
  getVideoOnDemandDetail,
  getVideoOnDemandTranscodeFormats,
} from '../api'
import type {
  ClientVideoOnDemandSortField,
  VideoOnDemandSortField,
  VideoOnDemandSortOrder,
} from '../api'
import { detailId } from '../../../utils/detailId'
import type { VideoOnDemandStatus, VideoOnDemandType } from '../types'

/**
 * The on-demand feature's reads: the paged catalogue, the detail the edit form draws, and
 * the one availability answer the table asks before drawing the transcode action.
 *
 * One hook per endpoint with its key in this file beside it, every `queryFn` passing React
 * Query's `AbortSignal` through to the API.
 */

/** One page of the table, keyed by everything the server filters, sorts and pages by. */
export const useVideoOnDemand = (params: {
  page: number
  pageSize: number
  search?: string
  categoryId?: string | null
  status?: VideoOnDemandStatus | null
  type?: VideoOnDemandType | null
  sortBy: VideoOnDemandSortField
  sortOrder: VideoOnDemandSortOrder
}) =>
  useQuery({
    queryKey: ['videoOnDemand', params],
    queryFn: ({ signal }) => getVideoOnDemand({ ...params, signal }),
  })

/**
 * The whole catalogue for a picker, for the reason `useAllEpgSources` gives: the stream form
 * needs every video to choose from, and it asks by name rather than by paging through a list
 * inside a form field.
 *
 * A separate key from the paged table's, so opening the stream form never disturbs the page
 * the operator was reading.
 */
export const useAllVideoOnDemand = () =>
  useQuery({
    queryKey: ['videoOnDemand', 'picker'],
    queryFn: ({ signal }) =>
      getVideoOnDemand({
        page: 1,
        pageSize: ALL_VIDEO_ON_DEMAND_PAGE_SIZE,
        sortBy: 'name',
        sortOrder: 'asc',
        signal,
      }),
  })

/**
 * One video in full. Not fetched on the add address, whose `id` is undefined - a create has
 * nothing to load, and asking would draw a spinner over a form that is ready.
 */
export const useVideoOnDemandDetail = (id: string | undefined) =>
  useQuery({
    queryKey: ['videoOnDemand', 'detail', id],
    queryFn: ({ signal }) => getVideoOnDemandDetail(detailId(id), signal),
    enabled: id !== undefined,
  })

/**
 * Whether the installation can transcode. The key is not parameterised because the answer is
 * a fact about the server, and the table reads one cached answer for every row.
 */
export const useVideoOnDemandTranscodeFormats = () =>
  useQuery({
    queryKey: ['videoOnDemand', 'transcodeFormats'],
    queryFn: ({ signal }) => getVideoOnDemandTranscodeFormats(signal),
  })

/** One page of the reseller on-demand table, under its own key. */
export const useResellerVideoOnDemand = (params: {
  page: number
  pageSize: number
  search?: string
  categoryId?: string | null
  status?: VideoOnDemandStatus | null
  type?: VideoOnDemandType | null
  sortBy: VideoOnDemandSortField
  sortOrder: VideoOnDemandSortOrder
}) =>
  useQuery({
    queryKey: ['resellerVideoOnDemand', params],
    queryFn: ({ signal }) => getResellerVideoOnDemand({ ...params, signal }),
  })

/** One page of the active on-demand catalogue for the client, under its own key. */
export const useClientVideoOnDemand = (params: {
  page: number
  pageSize: number
  search?: string
  sortBy: ClientVideoOnDemandSortField
  sortOrder: VideoOnDemandSortOrder
}) =>
  useQuery({
    queryKey: ['clientVideoOnDemand', params],
    queryFn: ({ signal }) => getClientVideoOnDemand({ ...params, signal }),
  })
