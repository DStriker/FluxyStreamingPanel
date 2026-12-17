import type { BulkItemWarning, FieldErrors } from '../../../types'

/**
 * How one row inside a reseller bulk run ended: the single-row code the client already knows,
 * plus what the row charged.
 *
 * Separate from the shared `BulkItemResponse` because a reseller row can spend credit and the
 * admin item cannot - `SubscriptionAction` has no `InsufficientCredits` member and must not grow
 * one. Mirrors `BulkResellerSubscriptionItemResponse`; `creditsCharged` is zero for every action
 * but `prolong`.
 */
export interface ResellerBulkItemResponse {
  /** The row this entry is about, as a uuid string. */
  id: string
  /** True when the operation changed that row, or the state it asked for held. */
  ok: boolean
  /** Machine readable outcome for this row alone, snake_case. */
  code: string
  /** English fallback for this row alone. */
  message: string
  /** Rejected fields, when the input was the problem, or null. */
  errors: FieldErrors
  /** Settings the operation cleared, or null when nothing was cleared. */
  warnings?: BulkItemWarning[] | null
  /** Credits this row charged; zero when it charged nothing. */
  creditsCharged: number
}
