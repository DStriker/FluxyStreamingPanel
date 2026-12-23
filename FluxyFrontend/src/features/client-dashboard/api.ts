import { apiGet } from '../../utils/http'
import type { ClientDashboardSnapshot } from './types'

/**
 * The client dashboard's one read: `GET /client/dashboard`.
 *
 * The backend composes the caller's own counters and both short previews from one request and
 * forces the subject from the token; the answer is `Cache-Control: no-store` and there is no
 * per-account cache. The contract lives in `types/ClientDashboardSnapshot.ts`.
 */
export const getClientDashboard = ({
  signal,
}: { signal?: AbortSignal } = {}): Promise<ClientDashboardSnapshot> =>
  apiGet<ClientDashboardSnapshot>('/client/dashboard', signal)
