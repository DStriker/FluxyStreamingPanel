import type { ResellerEpisode } from './ResellerEpisode'

/** One page of the reseller episode table of one series. */
export interface ResellerEpisodeList {
  /** The episodes this page holds. */
  items: ResellerEpisode[]
  /** How many episodes the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many episodes one page holds. */
  pageSize: number
}
