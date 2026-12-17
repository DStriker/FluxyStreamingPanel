import type { ResellerBulkItemResponse } from './ResellerBulkItemResponse'

/**
 * The answer to a reseller bulk run: what the run was called, how much of it landed, and how each
 * row ended - the counts and the per-row `creditsCharged`. Mirrors `BulkResellerSubscriptionResponse`.
 *
 * A 200 with per-row verdicts is the whole shape, exactly as the admin bulk answer is: the request
 * as a whole was carried out, and what happened to a particular row lives in `items`.
 */
export interface ResellerBulkResponse {
  /** Machine readable outcome of the run as a whole. */
  code: string
  /** English fallback sentence naming how much of it landed. */
  message: string
  /** How many rows the operation actually changed. */
  succeeded: number
  /** How many rows were refused. */
  failed: number
  /** One entry per identifier the request named, in the order it was named. */
  items: ResellerBulkItemResponse[]
}
