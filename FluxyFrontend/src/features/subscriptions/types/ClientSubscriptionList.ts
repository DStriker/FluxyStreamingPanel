import type { ClientSubscription } from './ClientSubscription'

/**
 * One page of the caller's own subscriptions, from `GET /client/subscriptions`.
 */
export interface ClientSubscriptionList {
  /** The subscriptions this page holds, in the requested order. */
  items: ClientSubscription[]
  /** How many subscriptions the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many subscriptions one page holds. */
  pageSize: number
}
