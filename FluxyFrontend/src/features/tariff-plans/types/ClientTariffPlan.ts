import type { TariffPlanDurationUnit } from './TariffPlanDurationUnit'

/**
 * One tariff plan as a client reads it, from `GET /client/tariff-plans`.
 *
 * Only the fields a plan chooser draws: name, trial flag, validity, deliverables, formats,
 * ceiling and bouquet names. Cost, group identifiers and counts, strict STB, restream,
 * multiple-country flags, timestamps and bouquet identifiers are deliberately absent.
 */
export interface ClientTariffPlan {
  /** Identifier of the plan, as text. */
  id: string
  /** Display name. */
  name: string
  /** Whether the plan is a free trial. */
  isTrial: boolean
  /** How much of `durationUnit` the plan lasts for. */
  durationValue: number
  /** The unit the validity period is counted in. */
  durationUnit: TariffPlanDurationUnit
  /** Whether the plan may be delivered as an M3U playlist. */
  supportsM3u: boolean
  /** Whether the plan may be delivered to a MAG device. */
  supportsMag: boolean
  /** Whether the plan may be delivered to an Enigma2 device. */
  supportsEnigma2: boolean
  /** Whether the plan may be delivered as an MPEG-TS stream. */
  outputMpegTs: boolean
  /** Whether the plan may be delivered as an HLS stream. */
  outputHls: boolean
  /** How many devices may be connected at the same time. */
  maxConnections: number
  /** The names of the bouquets the plan delivers, in the bouquets' own order. */
  bouquetNames: string[]
}
