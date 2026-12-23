import type { ClientDashboardRecentConnection } from './ClientDashboardRecentConnection'
import type { ClientDashboardSubscription } from './ClientDashboardSubscription'

/**
 * The whole answer of `GET /client/dashboard`.
 *
 * The four figures and both previews describe the caller's own subscriptions and connections.
 * Both lists are always arrays, never null, and the previews are cut by the server.
 */
export interface ClientDashboardSnapshot {
  /** When the server assembled the snapshot. */
  generatedAt: string
  /** How many of the caller's subscriptions are usable (active or trial). */
  usableSubscriptions: number
  /** How many connections are running right now across both media. */
  activeConnections: number
  /** How many subscriptions the caller holds in total. */
  totalSubscriptions: number
  /** Nearest expiry among usable subscriptions, or null when none has one. */
  nearestExpiryAt: string | null
  /** The usable subscriptions that expire soonest, capped by the server. */
  subscriptions: ClientDashboardSubscription[]
  /** The caller's newest connections, across both media, capped by the server. */
  recentConnections: ClientDashboardRecentConnection[]
}
