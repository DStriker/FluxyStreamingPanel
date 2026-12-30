import type { SubscriptionOutputFormat } from './SubscriptionOutputFormat'
import type { SubscriptionStatus } from './SubscriptionStatus'

/**
 * One row of the client's own subscriptions table, from `GET /client/subscriptions`.
 *
 * The exact allowlist the backend answers: plan name, expiry, computed state, effective ceiling,
 * live count, the three service identifiers, and the additive effective capability fields the
 * playlist download modal reads (`hasPlan`, `supportsPlaylist`, `supportsMag`, `supportsEnigma2`,
 * `outputFormats`). Owner, issuer, plan identity, cost, trial flags, locks, bouquets, derived
 * values, credits and audit timestamps are not part of this contract.
 */
export interface ClientSubscription {
  /** Identifier of the subscription, as text. */
  id: string
  /** Name of the attached tariff plan, or null. */
  tariffPlanName: string | null
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** Computed state: active, trial, blocked or expired. */
  status: SubscriptionStatus
  /** Effective connection ceiling, or null for unlimited. */
  maxConnections: number | null
  /** How many connections are running right now. */
  activeConnectionCount: number
  /** The playlist service's identifier, or null. */
  playlistId: string | null
  /** The MAG device's MAC, or null. */
  magMac: string | null
  /** The Enigma2 device's MAC, or null. */
  enigma2Mac: string | null
  /** Whether a tariff plan is attached to the subscription. */
  hasPlan: boolean
  /** Whether the effective plan (or plan-less subscription) allows a playlist. */
  supportsPlaylist: boolean
  /** Whether the effective plan allows a MAG device. */
  supportsMag: boolean
  /** Whether the effective plan allows an Enigma2 device. */
  supportsEnigma2: boolean
  /** Effective output formats, as the server's enum names (`mpegTs` / `hls`). */
  outputFormats: SubscriptionOutputFormat[]
}
