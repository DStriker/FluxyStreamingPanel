import type { ResellerUserLogRow } from './ResellerUserLogRow'

/**
 * `GET /reseller/user-logs` - one page of the caller's own audit history.
 *
 * The shape is the admin page's, restated for the narrower row: `total` is counted under the
 * same predicate the page is cut from - the subject included - so every filter and the order
 * are answered by the server rather than over the rows on screen.
 */
export interface ResellerUserLogRowList {
  /** Entries on this page, in the order asked for. */
  items: ResellerUserLogRow[]
  /** How many entries the same filter admits, all pages together. */
  total: number
  /** The page these entries are, one based. */
  page: number
  /** How many entries one page holds. */
  pageSize: number
}
