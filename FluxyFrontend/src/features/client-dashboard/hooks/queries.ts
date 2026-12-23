import { useQuery } from '@tanstack/react-query'
import { getClientDashboard } from '../api'

/**
 * The client dashboard's one read.
 *
 * The key carries no parameters because the route takes none - the subject is the session's
 * own account. The shared client's defaults stay untouched; the page's own 30-second timer is
 * the only thing that re-reads it on purpose.
 */
export const useClientDashboard = () =>
  useQuery({
    queryKey: ['client-dashboard'],
    queryFn: ({ signal }) => getClientDashboard({ signal }),
  })
