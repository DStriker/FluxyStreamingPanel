import type { ResellerDashboardActivityItem } from './ResellerDashboardActivityItem'
import type { ResellerDashboardSubscriptionItem } from './ResellerDashboardSubscriptionItem'

/**
 * The whole answer of `GET /reseller/dashboard`.
 *
 * The four counters come from four different sources - the connection log, the subscriptions,
 * the reseller's own account row and its user log - and shipping them together is what keeps
 * one screen's figures from describing four different moments.
 *
 * `activity` is newest first and `subscriptions` is soonest-expiry first; both are short
 * previews whose length the server decides (`ResellerDashboardLimits`), not pages a client
 * asks for a size of.
 *
 * `generatedAt` is when the server assembled the snapshot, as an ISO 8601 string with an
 * offset. The page's "Updated at" line is driven by the query's own `dataUpdatedAt` instead -
 * that is when this browser received the answer, which is what the visitor is looking at.
 */
export interface ResellerDashboardSnapshot {
  /** Moment the snapshot was assembled. */
  generatedAt: string
  /** Credit balance of the reseller's account. */
  credits: number
  /** How many connections of this reseller's subscriptions are running right now. */
  activeConnections: number
  /** How many distinct owners of those running connections - one viewer counts once. */
  usersWithActiveConnections: number
  /** How many of the reseller's subscriptions are active right now. */
  activeSubscriptions: number
  /** The latest events about the reseller's account, newest first. */
  activity: ResellerDashboardActivityItem[]
  /** The reseller's active subscriptions, soonest expiry first. */
  subscriptions: ResellerDashboardSubscriptionItem[]
}
