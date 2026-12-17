import type { SubscriptionStatus } from './SubscriptionStatus'
import type { SubscriptionOutputFormat } from './SubscriptionOutputFormat'

/**
 * The plan-derived values the reseller edit form draws as text, from `ResellerSubscriptionDetailResponse.derived`.
 *
 * The form shows what the attached plan decides (a ceiling, the formats, the three service
 * supports) without ever making it editable - the reseller patch has no field for any of them.
 */
export interface ResellerSubscriptionDerived {
  /** Connection ceiling the plan allows, or null for unlimited. */
  maxConnections: number | null
  /** Whether the plan allows restreaming. */
  isRestreamer: boolean
  /** The formats the plan delivers. */
  outputFormats: SubscriptionOutputFormat[]
  /** Whether the plan's MAG identifiers are checked strictly. */
  isStbLock: boolean
  /** Whether the plan pins the subscription to one country. */
  isCountryLock: boolean
  /** Whether the plan is a trial. */
  isTrial: boolean
  /** Whether the plan delivers a playlist. */
  supportsPlaylist: boolean
  /** Whether the plan delivers to a MAG device. */
  supportsMag: boolean
  /** Whether the plan delivers to an Enigma2 device. */
  supportsEnigma2: boolean
  /** The bouquets the plan delivers, as text. */
  bouquetIds: string[]
}

/**
 * One reseller-owned subscription in full, for the edit form and the detail read.
 *
 * The same shape the admin detail answers, with the issuer's name omitted: the row is always the
 * caller's, and the form draws the owner and the plan as read-only text beside the plan-derived
 * block. A separate type from `SubscriptionDetail` because the reseller form edits a narrower
 * field set and must not be handed the plan-owned fields as if they were writable.
 */
export interface ResellerSubscriptionDetail {
  /** Identifier of the subscription, as text. */
  id: string
  /** Identifier of the owner, as text. */
  userId: string
  /** Login name of the owner. */
  username: string
  /** The playlist service's identifier, or null. */
  playlistId: string | null
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** Identifier of the tariff plan, as text, or null. */
  tariffPlanId: string | null
  /** Name of the tariff plan, or null. */
  tariffPlanName: string | null
  /** Identifier of the preferred server, as text, or null. */
  preferredServerId: string | null
  /** Name of the preferred server, or null. */
  preferredServerName: string | null
  /** The computed state. */
  status: SubscriptionStatus
  /** Stored connection ceiling, or null for unlimited. */
  maxConnections: number | null
  /** Stored restreaming flag. */
  isRestreamer: boolean
  /** Stored addresses. Empty means no restriction. */
  ipWhitelist: string[]
  /** Stored user agents. Empty means no restriction. */
  userAgentWhitelist: string[]
  /** Stored provider lock flag. */
  isIspLock: boolean
  /** Stored country lock flag. */
  isCountryLock: boolean
  /** Stored trial flag. */
  isTrial: boolean
  /** Stored formats. */
  outputFormats: SubscriptionOutputFormat[]
  /** Stored MAG MAC, or null. */
  magMac: string | null
  /** Stored STB lock flag. */
  isStbLock: boolean
  /** Stored Enigma2 MAC, or null. */
  enigma2Mac: string | null
  /** The subscription's own bouquets, as text. */
  bouquetIds: string[]
  /** When the subscription was issued. */
  createdAt: string
  /** The plan-derived values while a plan is attached, or null. */
  derived: ResellerSubscriptionDerived | null
}
