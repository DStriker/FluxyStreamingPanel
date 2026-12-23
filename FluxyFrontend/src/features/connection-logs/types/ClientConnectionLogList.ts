import type { ClientConnectionLog } from './ClientConnectionLog'

/**
 * One page of the caller's own connection log, from `GET /client/connection-logs`.
 */
export interface ClientConnectionLogList {
  /** The connections this page holds, in the requested order. */
  items: ClientConnectionLog[]
  /** How many connections the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many connections one page holds. */
  pageSize: number
}
