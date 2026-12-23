import type { ClientIdentifierEditing } from './ClientIdentifierEditing'
import type { SubscriptionStatus } from './SubscriptionStatus'

/**
 * One of the caller's own subscriptions as the settings screen reads it, from
 * `GET /client/subscriptions/{id}`.
 *
 * The exact client allowlist: identity, plan name, expiry, state, the three service identifiers,
 * the two allowlists, the preferred server id/name, the stored provider lock and the
 * server-authoritative identifier-editing capability. No country/STB lock, plan identity, cost,
 * bouquet or audit timestamp travels here.
 */
export interface ClientSubscriptionDetail {
  /** Identifier of the subscription, as text. */
  id: string
  /** Name of the attached tariff plan, or null. */
  tariffPlanName: string | null
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** Computed state: active, trial, blocked or expired. */
  status: SubscriptionStatus
  /** The playlist service's identifier, or null. */
  playlistId: string | null
  /** The MAG device's MAC, or null. */
  magMac: string | null
  /** The Enigma2 device's MAC, or null. */
  enigma2Mac: string | null
  /** Stored IP/CIDR allowlist. Empty means no restriction. */
  ipWhitelist: string[]
  /** Stored user-agent allowlist. Empty means no restriction. */
  userAgentWhitelist: string[]
  /** Preferred server the subscription is placed on, or null for any server. */
  preferredServerId: string | null
  /** Display name of the preferred server, or null when none is set. */
  preferredServerName: string | null
  /** Stored provider-lock flag from the admin-parity setting. */
  isIspLock: boolean
  /** Which service identifiers the client may replace, and the reason when one is disabled. */
  identifierEditing: ClientIdentifierEditing
}
