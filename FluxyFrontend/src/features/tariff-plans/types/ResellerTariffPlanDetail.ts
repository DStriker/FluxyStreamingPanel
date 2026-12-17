import type { TariffPlanDurationUnit } from './TariffPlanDurationUnit'

/**
 * One plan in full as a reseller reads it, for the form's read-only summary:
 * `GET /reseller/tariff-plans/{id}`.
 *
 * Mirrors `ResellerTariffPlanDetailResponse` - every setting plus the relation identifiers the
 * summary never needs but the contract carries.
 */
export interface ResellerTariffPlanDetail {
  /** Identifier of the plan, as text. */
  id: string
  /** Display name. */
  name: string
  /** Whether the plan is a free trial. */
  isTrial: boolean
  /** Cost in credits. Zero is a free plan. */
  cost: number
  /** How much of `durationUnit` the plan lasts for. */
  durationValue: number
  /** The unit the validity period is counted in. */
  durationUnit: TariffPlanDurationUnit
  /** Whether the plan may be delivered as an M3U playlist. */
  supportsM3u: boolean
  /** Whether the plan may be delivered to a MAG set-top box. */
  supportsMag: boolean
  /** Whether the plan may be delivered to an Enigma2 receiver. */
  supportsEnigma2: boolean
  /** Whether the plan may be delivered as an MPEG-TS stream. */
  outputMpegTs: boolean
  /** Whether the plan may be delivered as an HLS stream. */
  outputHls: boolean
  /** Whether a MAG device's STB identifier is checked strictly. */
  strictStbDeviceId: boolean
  /** Whether a subscriber may restream the subscription. */
  allowRestream: boolean
  /** How many devices may be connected at the same time. */
  maxConnections: number
  /** Whether connections from different countries are allowed at the same time. */
  allowMultipleCountries: boolean
  /** Every group that may be sold the plan, as text. */
  userGroupIds: string[]
  /** Every bouquet the plan delivers, as text. */
  bouquetIds: string[]
  /** The names of every bouquet the plan delivers, in the same order as the ids. */
  bouquetNames: string[]
}
