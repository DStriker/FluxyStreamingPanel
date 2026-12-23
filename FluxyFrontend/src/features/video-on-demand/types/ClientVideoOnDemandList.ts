import type { ClientVideoOnDemand } from './ClientVideoOnDemand'

/**
 * One page of the active on-demand catalogue, from `GET /client/video-on-demand`.
 */
export interface ClientVideoOnDemandList {
  /** The items this page holds, in the requested order. */
  items: ClientVideoOnDemand[]
  /** How many items the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many items one page holds. */
  pageSize: number
}
