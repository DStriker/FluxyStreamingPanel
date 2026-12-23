import type { ClientTariffPlan } from './ClientTariffPlan'

/**
 * One page of the tariff plans available to the caller's current group, from
 * `GET /client/tariff-plans`.
 */
export interface ClientTariffPlanList {
  /** The plans this page holds, in the requested order. */
  items: ClientTariffPlan[]
  /** How many plans the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many plans one page holds. */
  pageSize: number
}
