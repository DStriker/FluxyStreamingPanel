import { useQuery } from '@tanstack/react-query'
import {
  getClientSubscription,
  getClientSubscriptions,
  getResellerSubscription,
  getResellerSubscriptionOwners,
  getResellerSubscriptions,
  getSubscription,
  getSubscriptions,
  lookupResellerOwner,
} from '../api'
import type { SubscriptionSortField, SubscriptionSortOrder } from '../api'
import type { SubscriptionStatus } from '../types'
import { detailId } from '../../../utils/detailId'

/**
 * The subscriptions feature's reads: one page of the table and one subscription in full.
 */

/**
 * One page of the subscriptions table.
 *
 * The key is the whole parameter set, so a search, a filter, an order or a page turn is a new
 * entry rather than an effect that had to notice one - the shape the streams table and the plans
 * table already use.
 */
export const useSubscriptions = (params: {
  page: number
  pageSize: number
  search: string
  ownerId?: string | null
  creatorId?: string | null
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
}) =>
  useQuery({
    queryKey: ['subscriptions', params],
    queryFn: ({ signal }) => getSubscriptions({ ...params, signal }),
  })

/**
 * One subscription in full, for the edit form.
 *
 * Disabled while there is no identifier, which is what makes one component serve the add address
 * as well as the edit one - an add form must not ask for a subscription it is about to create.
 * `detailId` is what states that invariant in code rather than in a cast.
 */
export const useSubscription = (id: string | undefined) =>
  useQuery({
    queryKey: ['subscription', id],
    queryFn: ({ signal }) => getSubscription(detailId(id), signal),
    enabled: id !== undefined,
  })

/**
 * The reseller surface's reads, beside the admin ones: one page of the caller's own subscriptions,
 * one of them in full, the distinct owners of those rows, and the typed-username lookup.
 *
 * Keys are kept separate (`resellerSubscriptions`, `resellerSubscription`, …) because the two
 * families answer different sets under the same shapes: sharing a key would let the admin cache
 * answer a reseller query, which is exactly the leak the fences exist to prevent.
 */

/** One page of the caller's own subscriptions, keyed by everything it filters and sorts by. */
export const useResellerSubscriptions = (params: {
  page: number
  pageSize: number
  search: string
  ownerId?: string | null
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
}) =>
  useQuery({
    queryKey: ['resellerSubscriptions', params],
    queryFn: ({ signal }) => getResellerSubscriptions({ ...params, signal }),
  })

/** One of the caller's own subscriptions in full. Disabled on the add address, like `useSubscription`. */
export const useResellerSubscription = (id: string | undefined) =>
  useQuery({
    queryKey: ['resellerSubscription', id],
    queryFn: ({ signal }) => getResellerSubscription(detailId(id), signal),
    enabled: id !== undefined,
  })

/** The distinct owners of the caller's own subscriptions - the owner filter's options. */
export const useResellerSubscriptionOwners = () =>
  useQuery({
    queryKey: ['resellerSubscriptionOwners'],
    queryFn: ({ signal }) => getResellerSubscriptionOwners(signal),
  })

/**
 * Resolves a typed username as a possible owner: the form's found / not-found state.
 *
 * Disabled while the name is blank, which is the idle state - an empty name is not a lookup and
 * must not cost a request. The key is the trimmed name, so a retype to a different name is a new
 * query and the debounce in the page is what keeps a keystroke from being a request.
 */
export const useResellerOwnerLookup = (username: string) => {
  const trimmed = username.trim()

  return useQuery({
    queryKey: ['resellerOwnerLookup', trimmed],
    queryFn: ({ signal }) => lookupResellerOwner(trimmed, signal),
    enabled: trimmed.length > 0,
  })
}

/** One page of the caller's own subscriptions as a client, under its own key. */
export const useClientSubscriptions = (params: {
  page: number
  pageSize: number
  search: string
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
}) =>
  useQuery({
    queryKey: ['clientSubscriptions', params],
    queryFn: ({ signal }) => getClientSubscriptions({ ...params, signal }),
  })

/** One of the caller's own subscriptions in full, for the read-only settings page. */
export const useClientSubscription = (id: string | undefined) =>
  useQuery({
    queryKey: ['clientSubscription', id],
    queryFn: ({ signal }) => getClientSubscription(detailId(id), signal),
    enabled: id !== undefined,
  })
