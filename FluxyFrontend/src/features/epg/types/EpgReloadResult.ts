import type { EpgReloadFailure } from './EpgReloadFailure'

/**
 * The answer of a manual programme guide reload: `POST /admin/epg-sources/reload`.
 *
 * Carries the aggregate counts and the safe per-source failure list. `failedSources` is always
 * present on a completed `200` from the current server (`[]` on a clean or zero-source run),
 * while `sourcesDue` is still deliberately absent. Partial failures still answer `200` with
 * `sourcesFailed > 0`.
 */
export interface EpgReloadResult {
  /** Machine readable outcome: `epg_reload_completed`. */
  code: string
  /** Human readable fallback, in English. */
  message: string
  /** How many sources the sweep read. */
  sourcesConsidered: number
  /** How many sources were fetched, parsed and persisted. */
  sourcesRefreshed: number
  /** How many sources failed at fetch, parse or persistence. */
  sourcesFailed: number
  /** How many programme rows were stored across the refreshed sources. */
  programmesStored: number
  /** How many programme elements were skipped as invalid across refreshed sources. */
  programmesSkipped: number
  /** How many stale programme rows were deleted across every source. */
  rowsPruned: number
  /** Sources that failed at fetch, parse or persistence, in sweep/source-list order. */
  failedSources: EpgReloadFailure[]
}
