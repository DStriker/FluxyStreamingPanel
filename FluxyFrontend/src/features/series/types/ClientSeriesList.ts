import type { ClientSeries } from './ClientSeries'

/**
 * One page of the active series catalogue, from `GET /client/series`.
 */
export interface ClientSeriesList {
  /** The series this page holds, in the requested order. */
  items: ClientSeries[]
  /** How many series the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many series one page holds. */
  pageSize: number
}
