import type { TariffPlanDurationUnit } from './TariffPlanDurationUnit'

/**
 * One plan as a reseller reads it, from `GET /reseller/tariff-plans`:
 * the admin row's settings plus `cost`, without the relation identifiers.
 *
 * The field names are the backend contract's (`ResellerTariffPlanResponse`). Distinct from
 * `TariffPlan` only in the source endpoint; the two carry the same settings, because the
 * read-only reseller screen draws the same columns including cost.
 */
export interface ResellerTariffPlan {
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
  /** How many user groups may be sold the plan. */
  userGroupCount: number
  /** How many bouquets the plan delivers. */
  bouquetCount: number
  /** The names of the bouquets the plan delivers, in the bouquets' own order. */
  bouquetNames: string[]
}
