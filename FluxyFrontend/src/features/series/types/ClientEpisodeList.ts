import type { ClientEpisode } from './ClientEpisode'

/**
 * One page of active episodes of one active series, from
 * `GET /client/series/{seriesId}/episodes`.
 */
export interface ClientEpisodeList {
  /** The episodes this page holds, in the requested order. */
  items: ClientEpisode[]
  /** How many active episodes the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many episodes one page holds. */
  pageSize: number
}
