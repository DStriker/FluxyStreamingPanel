import type { ResellerSubscription } from './ResellerSubscription'

/**
 * One page of the reseller subscriptions table, with the count its pager is built from.
 *
 * `total` counts only the caller's own rows under the same filter - the backend forces
 * `reseller_id = subject` before it counts. The shape mirrors `ResellerSubscriptionPageResponse`.
 */
export interface ResellerSubscriptionList {
  /** The subscriptions this page holds, in the requested order. */
  items: ResellerSubscription[]
  /** How many subscriptions the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many subscriptions one page holds. */
  pageSize: number
}
