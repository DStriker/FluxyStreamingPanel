import { apiFetch, apiGet } from '../../utils/http'
import type { MessageResponse } from '../../types'
import type { ResellerUserLogRowList, UserLogRecordType, UserLogRowList } from './types'

/**
 * The user audit log: the admin's page of it, the caller's own page, and the whole-table clear.
 *
 * Three endpoints and nothing else, because the log is read and wiped. Nothing here writes an
 * entry - a row is written by the flow it describes, through the server's single fail-open
 * write path, and an operator editing the trail by hand would make it evidence of nothing.
 * There is no `editUserLogs` permission either: `viewUserLogs` gates both admin calls.
 *
 * The reseller read is separate from the admin one: its subject comes from the token, it takes
 * no account, group or network filter, and it answers a narrower row.
 */

/**
 * The columns the log may be ordered by, as the query-string spelling.
 *
 * Both are stored columns of the row. `username` is resolved for the page (it is the joined
 * account's current name, or the typed identifier recovered from the description), so an
 * order on it would order a page the server had already cut - which is why the table offers
 * two sortable headers and no more.
 */
export type UserLogSortField = 'createdAt' | 'recordType'

export type UserLogSortOrder = 'asc' | 'desc'

/** The page size the pager offers, which is also the server's default. */
export const USER_LOGS_PAGE_SIZE = 20

/**
 * The filters that narrow the list beyond the shared five parameters.
 *
 * All nine are optional. `userIds`, `groupIds` and `recordTypes` are **repeated** query
 * parameters - `?userIds=a&userIds=b` names two accounts - and each element is judged on its
 * own by the server: one bad element refuses the whole filter with a 400 under that
 * parameter's own name. That is why the page only ever writes values its pickers and its
 * read-back guards produced (`withFilterList` / `listParam`).
 *
 * `groupIds` matches the account's **current** group, so naming a group excludes rows about
 * unknown accounts - a row with no account belongs to no group.
 *
 * `ip`, `country` and `isp` are the connection log's three network filters, parameter for
 * parameter, because the shared `ConnectionNetworkCell` writes the same keys on either screen.
 * `ip` and `isp` keep the stored value exactly, case included; `country` is canonicalised by
 * the server to upper-case ISO alpha-2, so a hand-typed `de` means `DE`. A blank value is "no
 * filter", and a null column never matches.
 *
 * `dateFrom`/`dateTo` are one inclusive range over `createdAt`, each side optional, written
 * by the page's picker as the first/last millisecond of the chosen day in the account's zone
 * (see `dateRange.ts`).
 */
export interface UserLogFilters {
  /** Accounts to keep, or an empty/absent list for every account. */
  userIds?: readonly string[]
  /** Current groups of those accounts to keep, or an empty/absent list for every group. */
  groupIds?: readonly string[]
  /** Record types to keep, or an empty/absent list for every type. */
  recordTypes?: readonly UserLogRecordType[]
  /** Address to keep, compared exactly. */
  ip?: string | null
  /** Upper-case ISO alpha-2 country. */
  country?: string | null
  /** Provider name, compared exactly. */
  isp?: string | null
  /** Earliest creation instant to keep, inclusive, as an ISO 8601 date-time. */
  dateFrom?: string | null
  /** Latest creation instant to keep, inclusive, as an ISO 8601 date-time. */
  dateTo?: string | null
}

/** Everything one page request carries. */
export interface UserLogQuery extends UserLogFilters {
  page: number
  pageSize: number
  search?: string
  sortBy: UserLogSortField
  sortOrder: UserLogSortOrder
}

/**
 * The reseller's own history: the admin query minus every identity and network filter.
 *
 * `recordTypes` is the only filter the endpoint keeps, because it is a property of an event
 * rather than of another account. `userIds`, `groupIds`, `ip`, `country` and `isp` are
 * deliberately absent: the endpoint scopes the list to the token's subject and reads none of
 * them, so a field here would be a control that looks like a filter and is ignored.
 */
export interface ResellerUserLogQuery {
  page: number
  pageSize: number
  search?: string
  recordTypes?: readonly UserLogRecordType[]
  dateFrom?: string | null
  dateTo?: string | null
  sortBy: UserLogSortField
  sortOrder: UserLogSortOrder
}

/**
 * One page of the log: `GET /admin/user-logs`.
 *
 * Built with `URLSearchParams` for the reason every other list query is: a search term
 * containing `+` or `&` is searched for rather than reinterpreted, and an absent filter is
 * left off the request instead of being sent as the string `"null"`. The three list filters
 * are appended once per value - `set` would keep only the last, which would silently narrow
 * the table to one account of the chosen three - while the network filters are single values.
 */
export const getUserLogs = ({
  page,
  pageSize,
  search,
  userIds,
  groupIds,
  recordTypes,
  ip,
  country,
  isp,
  dateFrom,
  dateTo,
  sortBy,
  sortOrder,
  signal,
}: UserLogQuery & { signal?: AbortSignal }): Promise<UserLogRowList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (ip) query.set('ip', ip)
  if (country) query.set('country', country)
  if (isp) query.set('isp', isp)
  if (dateFrom) query.set('dateFrom', dateFrom)
  if (dateTo) query.set('dateTo', dateTo)

  for (const userId of userIds ?? []) query.append('userIds', userId)
  for (const groupId of groupIds ?? []) query.append('groupIds', groupId)
  for (const recordType of recordTypes ?? []) query.append('recordTypes', recordType)

  return apiGet<UserLogRowList>(`/admin/user-logs?${query.toString()}`, signal)
}

/**
 * One page of the caller's own history: `GET /reseller/user-logs`.
 *
 * `recordTypes` is the one filter this endpoint keeps, and it is appended once per value like
 * the admin read's. **An empty element is dropped rather than sent**: `?recordTypes=` with an
 * empty value is a refusal on the wire, not "no filter", so the loop skips a blank value the
 * address might carry. The account, group and network filters do not exist here at all - the
 * subject comes from the token.
 */
export const getResellerUserLogs = ({
  page,
  pageSize,
  search,
  recordTypes,
  dateFrom,
  dateTo,
  sortBy,
  sortOrder,
  signal,
}: ResellerUserLogQuery & { signal?: AbortSignal }): Promise<ResellerUserLogRowList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (dateFrom) query.set('dateFrom', dateFrom)
  if (dateTo) query.set('dateTo', dateTo)

  for (const recordType of recordTypes ?? []) {
    if (recordType) query.append('recordTypes', recordType)
  }

  return apiGet<ResellerUserLogRowList>(`/reseller/user-logs?${query.toString()}`, signal)
}

/**
 * Deletes every row of the log: `DELETE /admin/user-logs`.
 *
 * It sends **no filter and no identifier**, and that is the command: the button says "clear
 * the log", so the whole table goes whatever the reader had narrowed the screen to. The
 * endpoint ignores a query string on purpose, and repeating the call on an empty table is
 * the same success - the state the caller asked for is the state that holds.
 */
export const clearUserLogs = ({
  csrfToken,
}: {
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch('/admin/user-logs', {
    method: 'DELETE',
    csrfToken,
  })
