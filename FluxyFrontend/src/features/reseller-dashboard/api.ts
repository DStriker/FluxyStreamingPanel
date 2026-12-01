import { apiGet } from '../../utils/http'
import type { ResellerDashboardSnapshot } from './types'

/**
 * The reseller dashboard's one read: `GET /reseller/dashboard`.
 *
 * The endpoint composes four counters and two short previews from four different sources and
 * answers them together, so a screen that refreshes every thirty seconds opens one request
 * rather than four that could disagree about the moment. It is gated by the Reseller role
 * alone - there is no permission under it, because the base Reseller group holds none - and
 * the answer is `Cache-Control: no-store`, per-account and never cached.
 *
 * The contract is in `types/ResellerDashboardSnapshot.ts`, which is the shape the backend was
 * written against.
 */
export const getResellerDashboard = ({
  signal,
}: { signal?: AbortSignal } = {}): Promise<ResellerDashboardSnapshot> =>
  apiGet<ResellerDashboardSnapshot>('/reseller/dashboard', signal)
