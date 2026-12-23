import { useQuery } from '@tanstack/react-query'
import {
  getClientServerOptions,
  getResellerServerOptions,
  getServer,
  getServerOptions,
  getServers,
} from '../api'
import type { ServerSortField, ServerSortOrder } from '../api'
import { detailId } from '../../../utils/detailId'

/**
 * The servers feature's reads: one page of the table, one server in full, and the picker the
 * subscription and stream forms draw.
 *
 * One hook per endpoint with its key in this file beside it, every `queryFn` passing React
 * Query's `AbortSignal` through to the API.
 */

/** One page of the table, keyed by everything the server searches, sorts and pages by. */
export const useServers = (params: {
  page: number
  pageSize: number
  search?: string
  sortBy: ServerSortField
  sortOrder: ServerSortOrder
}) =>
  useQuery({
    queryKey: ['servers', params],
    queryFn: ({ signal }) => getServers({ ...params, signal }),
  })

/**
 * One server in full, for the edit form.
 *
 * Disabled while there is no identifier, which is what makes one component serve the add
 * address as well as the edit one. `detailId` states that invariant in code rather than in a
 * cast.
 */
export const useServer = (id: string | undefined) =>
  useQuery({
    queryKey: ['servers', 'detail', id],
    queryFn: ({ signal }) => getServer(detailId(id), signal),
    enabled: id !== undefined,
  })

/**
 * Every server as a picker entry - what the subscription and stream forms offer.
 *
 * Its own key and its own endpoint: the picker is gated by the subscription or stream read
 * grants, so a form that may be opened at all can fill it, and the table's page query is
 * neither needed nor permitted there.
 */
export const useAllServers = () =>
  useQuery({
    queryKey: ['servers', 'options'],
    queryFn: ({ signal }) => getServerOptions(signal),
  })

/**
 * Every server as a picker entry, read through the **reseller** route: what the reseller form's
 * preferred-server field and the bulk "set preferred server" dialog offer.
 *
 * Its own endpoint and its own key - the admin options route 403s a reseller, so a reseller page
 * that reached for `useAllServers` would draw an empty picker behind a refusal the probe never
 * sees.
 */
export const useResellerServerOptions = () =>
  useQuery({
    queryKey: ['servers', 'resellerOptions'],
    queryFn: ({ signal }) => getResellerServerOptions(signal),
  })

/**
 * Every server as a picker entry, read through the **client** route for the subscription
 * settings page's preferred-server select.
 *
 * Its own endpoint, key and minimal `{id, name}` shape: the admin and reseller options endpoints
 * refuse a client session, and the client contract exposes no admin-only server fields.
 */
export const useClientServerOptions = () =>
  useQuery({
    queryKey: ['servers', 'clientOptions'],
    queryFn: ({ signal }) => getClientServerOptions(signal),
  })
