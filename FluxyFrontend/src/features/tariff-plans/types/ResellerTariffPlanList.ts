import type { ResellerTariffPlan } from './ResellerTariffPlan'

/**
 * One page of the reseller plan table, with the count its pager is built from.
 *
 * Mirrors `ResellerTariffPlanPageResponse`; `total` counts only the plans the same filter admits
 * within the scope the server applied (the caller's group, or a resolved owner's).
 */
export interface ResellerTariffPlanList {
  /** The plans this page holds, in the requested order. */
  items: ResellerTariffPlan[]
  /** How many plans the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many plans one page holds. */
  pageSize: number
}
