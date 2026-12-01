import { useQuery } from '@tanstack/react-query'
import { getResellerDashboard } from '../api'

/**
 * The reseller dashboard's one read.
 *
 * The key carries no parameters because the endpoint takes none - the subject is the
 * session's own account and the snapshot is the whole screen. No cache overrides are set:
 * the shared client's `staleTime: 0`, `retry: false` and focus/reconnect rules are the
 * decision (see `src/utils/queryClient.ts`), and the page's 30-second timer is the only
 * thing that re-reads it on purpose.
 */
export const useResellerDashboard = () =>
  useQuery({
    queryKey: ['reseller-dashboard'],
    queryFn: ({ signal }) => getResellerDashboard({ signal }),
  })
