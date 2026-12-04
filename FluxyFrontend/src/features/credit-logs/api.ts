import { apiFetch, apiGet } from '../../utils/http'
import type { MessageResponse } from '../../types'
import type { CreditLogList, ResellerCreditLogList } from './types'

/**
 * The reseller credit log: the admin's page of it, the caller's own page, and the whole-table
 * clear.
 *
 * Three endpoints and nothing else, because the log is read and wiped. Nothing here issues or
 * spends credit: those writes belong to the account create and update flows, which change the
 * balance and stage its log row in one save - a POST declared here would be a second way to
 * change a balance behind the account service's back.
 *
 * The reseller read is separate from the admin one for the same reason the backend routes are:
 * the reseller's subject comes from the token and the query names no identifier, so an
 * account can never read another's history through it.
 */

/**
 * The columns the log may be ordered by, as the query-string spelling.
 *
 * Both are columns of the ledger row. The reseller's username is joined for the page, so an
 * order on it would order a page the server had already cut - which is why the table offers
 * two sortable headers and no more.
 */
export type CreditLogSortField = 'createdAt' | 'amount'

export type CreditLogSortOrder = 'asc' | 'desc'

/** The page size the pager offers, which is also the server's default. */
export const CREDIT_LOGS_PAGE_SIZE = 20

/**
 * The filters that narrow the list beyond the shared five parameters.
 *
 * `resellerId` keeps one reseller's history; `dateFrom` and `dateTo` are one inclusive range
 * over `created_at`, each side optional. The two bounds are written by the toolbar's picker
 * as the first/last millisecond of the chosen day in the account's zone (see
 * `dateRange.ts`), and a single-sided range leaves the other side absent.
 */
export interface CreditLogFilters {
  /** Reseller to keep, or null/absent for every reseller. */
  resellerId?: string | null
  /** Earliest creation instant to keep, inclusive, as an ISO 8601 date-time. */
  dateFrom?: string | null
  /** Latest creation instant to keep, inclusive, as an ISO 8601 date-time. */
  dateTo?: string | null
}

/** Everything one page request carries. */
export interface CreditLogQuery extends CreditLogFilters {
  page: number
  pageSize: number
  search?: string
  sortBy: CreditLogSortField
  sortOrder: CreditLogSortOrder
}

/**
 * The reseller's own history: everything the admin query carries **except** `resellerId`.
 *
 * That omission is the contract, not an oversight. `GET /reseller/credit-logs` scopes the
 * list to the subject on the token and reads no identifier from the query, so a field here
 * would be a filter the endpoint ignores - a control that looks like it narrows and does
 * not. The type therefore cannot even name it.
 */
export interface ResellerCreditLogQuery {
  page: number
  pageSize: number
  search?: string
  dateFrom?: string | null
  dateTo?: string | null
  sortBy: CreditLogSortField
  sortOrder: CreditLogSortOrder
}

/**
 * One page of the log: `GET /admin/credit-logs`.
 *
 * Built with `URLSearchParams` for the reason every other list query is: a search term
 * containing `+` or `&` is searched for rather than reinterpreted, and an absent filter is
 * left off the request instead of being sent as the string `"null"`.
 */
export const getCreditLogs = ({
  page,
  pageSize,
  search,
  resellerId,
  dateFrom,
  dateTo,
  sortBy,
  sortOrder,
  signal,
}: CreditLogQuery & { signal?: AbortSignal }): Promise<CreditLogList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (resellerId) query.set('resellerId', resellerId)
  if (dateFrom) query.set('dateFrom', dateFrom)
  if (dateTo) query.set('dateTo', dateTo)

  return apiGet<CreditLogList>(`/admin/credit-logs?${query.toString()}`, signal)
}

/**
 * One page of the caller's own history: `GET /reseller/credit-logs`.
 *
 * Built exactly as the admin read is, minus `resellerId`: the endpoint reads the subject from
 * the token and names no identifier in the query, so there is no filter to write here that
 * would not be ignored. A blank bound is "no bound", which is why the same `if (dateFrom)`
 * guard applies - `?dateTo=` on the wire would be refused as an unparseable instant.
 */
export const getResellerCreditLogs = ({
  page,
  pageSize,
  search,
  dateFrom,
  dateTo,
  sortBy,
  sortOrder,
  signal,
}: ResellerCreditLogQuery & { signal?: AbortSignal }): Promise<ResellerCreditLogList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (dateFrom) query.set('dateFrom', dateFrom)
  if (dateTo) query.set('dateTo', dateTo)

  return apiGet<ResellerCreditLogList>(`/reseller/credit-logs?${query.toString()}`, signal)
}

/**
 * Deletes every row of the log: `DELETE /admin/credit-logs`.
 *
 * It sends **no filter and no identifier**, and that is the command: the button says "clear
 * all logs", so the whole table goes whatever the reader had narrowed the screen to.
 * Repeating it on an empty table is the same success - the state the caller asked for is the
 * state that holds.
 */
export const clearCreditLogs = ({
  csrfToken,
}: {
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch('/admin/credit-logs', {
    method: 'DELETE',
    csrfToken,
  })
