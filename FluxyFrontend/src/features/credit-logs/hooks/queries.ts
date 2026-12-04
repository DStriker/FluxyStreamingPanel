import { useQuery } from '@tanstack/react-query'
import { getCreditLogs, getResellerCreditLogs } from '../api'
import type { CreditLogQuery, ResellerCreditLogQuery } from '../api'

/**
 * The credit log's two reads: the admin's page of it, and the reseller's own.
 *
 * The key **is** the parameters, so a filter change, a page turn or a different order is a
 * new query rather than an effect that had to notice one - the same rule every other
 * feature's reads follow here. The reseller read keeps its own key: the two requests answer
 * different sets under the same shape, and one key would let either serve the other's rows.
 */
export const useCreditLogs = (params: CreditLogQuery) =>
  useQuery({
    queryKey: ['creditLogs', params],
    queryFn: ({ signal }) => getCreditLogs({ ...params, signal }),
  })

/** Optional switches for the reseller's own read. */
interface UseResellerCreditLogsOptions {
  /** Whether to ask at all. Defaults to true; the page passes nothing. */
  enabled?: boolean
}

export const useResellerCreditLogs = (
  params: ResellerCreditLogQuery,
  { enabled = true }: UseResellerCreditLogsOptions = {},
) =>
  useQuery({
    queryKey: ['resellerCreditLogs', params],
    queryFn: ({ signal }) => getResellerCreditLogs({ ...params, signal }),
    enabled,
  })
