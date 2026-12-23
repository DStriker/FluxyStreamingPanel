import { useQuery } from '@tanstack/react-query'
import {
  getClientConnectionLogs,
  getConnectionLogs,
  getResellerConnectionLogs,
} from '../api'
import type { ClientConnectionLogQuery, ConnectionLogQuery } from '../api'

/**
 * The connection log's two reads: the admin's page of it, and the reseller's own.
 *
 * The key **is** the parameters, so a filter change, a page turn or a different medium is a new
 * query rather than an effect that had to notice one - the same rule every other feature's
 * reads follow here. The reseller read keeps its own key: the two endpoints answer different
 * sets under the same shape, and one key would let either serve the other's rows.
 */
export const useConnectionLogs = (params: ConnectionLogQuery) =>
  useQuery({
    queryKey: ['connectionLogs', params],
    queryFn: ({ signal }) => getConnectionLogs({ ...params, signal }),
  })

/**
 * One page of the caller's own connections: `GET /reseller/connection-logs`.
 *
 * The subject is forced by the server, so the parameters are exactly the admin read's minus any
 * identifier the route would ignore. Its key is namespaced (`resellerConnectionLogs`) so the two
 * families cannot serve one another's cache.
 */
export const useResellerConnectionLogs = (params: ConnectionLogQuery) =>
  useQuery({
    queryKey: ['resellerConnectionLogs', params],
    queryFn: ({ signal }) => getResellerConnectionLogs({ ...params, signal }),
  })

/** One page of the caller's own connections as a client, under its own key. */
export const useClientConnectionLogs = (params: ClientConnectionLogQuery) =>
  useQuery({
    queryKey: ['clientConnectionLogs', params],
    queryFn: ({ signal }) => getClientConnectionLogs({ ...params, signal }),
  })
