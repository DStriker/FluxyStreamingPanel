import { useQuery } from '@tanstack/react-query'
import {
  getClientTariffPlans,
  getResellerTariffPlan,
  getResellerTariffPlans,
  getTariffPlan,
  getTariffPlans,
} from '../api'
import type { TariffPlanSortField, TariffPlanSortOrder } from '../api'
import { detailId } from '../../../utils/detailId'

/**
 * The tariff plans feature's reads: one page of the table, and one plan in full.
 */

/**
 * One page of the plans table.
 *
 * The key is the whole parameter set, so a search, an order or a page turn is a new entry
 * rather than an effect that had to notice one - the shape the streams table and the guide
 * sources table already use.
 */
export const useTariffPlans = (params: {
  page: number
  pageSize: number
  search: string
  sortBy: TariffPlanSortField
  sortOrder: TariffPlanSortOrder
}) =>
  useQuery({
    queryKey: ['tariffPlans', params],
    queryFn: ({ signal }) => getTariffPlans({ ...params, signal }),
  })

/**
 * One plan in full, for the edit form.
 *
 * Disabled while there is no identifier, which is what makes one component serve the add
 * address as well as the edit one - an add form must not ask for a plan it is about to create.
 * `detailId` is what states that invariant in code rather than in a cast.
 */
export const useTariffPlan = (id: string | undefined) =>
  useQuery({
    queryKey: ['tariffPlan', id],
    queryFn: ({ signal }) => getTariffPlan(detailId(id), signal),
    enabled: id !== undefined,
  })

/**
 * The reseller plan reads, beside the admin ones. Keys are kept separate because the two
 * endpoints answer different scopes: the admin list is the installation's, this one is the
 * caller's own group (or a resolved owner's).
 */

/** One page of the sellable plans, keyed by everything it filters, sorts and pages by. */
export const useResellerTariffPlans = (params: {
  page: number
  pageSize: number
  search: string
  ownerId?: string | null
  sortBy: TariffPlanSortField
  sortOrder: TariffPlanSortOrder
}) =>
  useQuery({
    queryKey: ['resellerTariffPlans', params],
    queryFn: ({ signal }) => getResellerTariffPlans({ ...params, signal }),
  })

/**
 * One plan in full, for the form's read-only summary. Disabled while there is no identifier, so
 * the create form - which has no plan yet - never asks for one.
 */
export const useResellerTariffPlan = (id: string | null | undefined) =>
  useQuery({
    queryKey: ['resellerTariffPlan', id],
    queryFn: ({ signal }) => getResellerTariffPlan(detailId(id ?? undefined), signal),
    enabled: id !== null && id !== undefined,
  })

/** One page of the plans available to the client's current group, under its own key. */
export const useClientTariffPlans = (params: {
  page: number
  pageSize: number
  search: string
  sortBy: 'name'
  sortOrder: TariffPlanSortOrder
}) =>
  useQuery({
    queryKey: ['clientTariffPlans', params],
    queryFn: ({ signal }) => getClientTariffPlans({ ...params, signal }),
  })
