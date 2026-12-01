/**
 * One of the reseller's active subscriptions, as the dashboard's expiry list draws it.
 *
 * `status` is the computed lower-case state the subscription list already answers. The
 * endpoint filters for active subscriptions, so every row this preview carries is `'active'`
 * today - but the wire name is the same four-value vocabulary
 * (`active` / `trial` / `blocked` / `expired`), and widening the filter later must not mean
 * rewriting a contract that never should have narrowed it. It stays a union, mirroring
 * `features/subscriptions/types/SubscriptionStatus.ts`, so the tag's label can be looked up
 * through the existing `subscriptions.statuses.*` keys.
 *
 * `maxConnections` is the effective ceiling (the attached plan's value while one is
 * attached); null means unlimited. `expireAt` null means the subscription never expires.
 */
export interface ResellerDashboardSubscriptionItem {
  /** Identifier of the subscription, as text. */
  id: string
  /** Login name of the subscription's owner. */
  ownerUsername: string
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** The computed state, as the wire name of the member. */
  status: 'active' | 'trial' | 'blocked' | 'expired'
  /** How many connections are running under it right now. */
  activeConnectionCount: number
  /** Effective connection ceiling, or null for unlimited. */
  maxConnections: number | null
}
