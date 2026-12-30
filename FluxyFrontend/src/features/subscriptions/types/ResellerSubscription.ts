import type { SubscriptionOutputFormat } from './SubscriptionOutputFormat'
import type { SubscriptionStatus } from './SubscriptionStatus'
import type { TariffPlanDurationUnit } from './TariffPlanDurationUnit'

/**
 * One row of the reseller subscriptions table - the admin row minus the issuer, plus the plan's
 * price for the prolongation confirmation.
 *
 * A separate type from `Subscription` rather than a flag on it, because the two answers are
 * different shapes: the reseller list drops `creatorUsername` (every row is the caller's own, so
 * an issuer column would name one account on every line) and carries `tariffPlanCost` (the
 * renewal dialog has to say what the prolongation will charge). The field names are the backend
 * contract's, camel-cased - `ResellerSubscriptionItemResponse`.
 */
export interface ResellerSubscription {
  /** Identifier of the subscription, as text. */
  id: string
  /** Identifier of the owner, as text. */
  userId: string
  /** Login name of the owner. */
  username: string
  /** Whether the owner's effective status is Blocked. */
  ownerBlocked: boolean
  /** Identifier of the tariff plan, as text, or null. */
  tariffPlanId: string | null
  /** Name of that plan, or null. */
  tariffPlanName: string | null
  /** How many `tariffPlanDurationUnit` the attached plan lasts for, or null when there is none. */
  tariffPlanDurationValue: number | null
  /** The unit that length is counted in, or null when there is no plan. */
  tariffPlanDurationUnit: TariffPlanDurationUnit | null
  /** Price of one period of the attached plan in credits, or null when there is no plan. */
  tariffPlanCost: number | null
  /** When the subscription was issued. */
  createdAt: string
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** Whether the subscription counts as a trial - the plan's answer when one is attached. */
  isTrial: boolean
  /** The computed state. */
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
  /** Whether the effective plan allows a playlist. */
  supportsPlaylist: boolean
  /** Whether the effective plan allows a MAG device. */
  supportsMag: boolean
  /** Whether the effective plan allows an Enigma2 device. */
  supportsEnigma2: boolean
  /** Effective output formats, as the server's enum names (`mpegTs` / `hls`). */
  outputFormats: SubscriptionOutputFormat[]
}
