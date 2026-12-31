import { apiFetch, apiGet } from '../../utils/http'
import type { MessageResponse } from '../../types'
import type {
  ClientSubscriptionDetail,
  ClientSubscriptionList,
  ClientSubscriptionUpdate,
  ResellerBulkResponse,
  ResellerOwnerLookup,
  ResellerSubscriptionDetail,
  ResellerSubscriptionList,
  ResellerSubscriptionOwner,
  ResetSubscriptionConnections,
  SubscriptionDetail,
  SubscriptionList,
  SubscriptionStatus,
} from './types'
import { toCreateBody, toUpdateBody } from './subscriptionBody'
import type { SubscriptionValues } from './subscriptionBody'

export type { SubscriptionValues } from './subscriptionBody'

/**
 * The subscriptions: the rows an operator issues, the page of them the table draws, and the
 * writes its form and row actions send.
 *
 * The domain has three shapes and this module keeps them apart. A list row is what the table
 * draws, including the *effective* service support its subrows decide their "add a service"
 * buttons from. The detail is what the edit form reads - the stored values plus the plan-derived
 * block. `SubscriptionValues` is what either write sends.
 */

/** The columns the table may be ordered by, as the query-string spelling. */
export type SubscriptionSortField = 'createdAt' | 'expireAt'

export type SubscriptionSortOrder = 'asc' | 'desc'

/** The page size the pager opens with, which is also the server's default. */
export const SUBSCRIPTIONS_PAGE_SIZE = 20

/**
 * The ten collective operations the bulk endpoint accepts.
 *
 * The first three are the ones a selection is collectivised for - move it to another plan, hand it
 * to another issuer, remove it - and the four after them are the per-field clears a row would
 * otherwise have to be opened for. The last two pin the selection to one server, or clear that
 * pin.
 */
export type BulkSubscriptionAction =
  | 'change-tariff'
  | 'change-creator'
  | 'delete'
  | 'delete-playlist'
  | 'delete-mag'
  | 'delete-enigma2'
  | 'prolong'
  | 'block-owner'
  | 'change-server'
  | 'clear-server'

/** The body a bulk run sends: the action, the ids and the one value it writes. */
export interface BulkSubscriptionsPayload {
  action: BulkSubscriptionAction
  ids: string[]
  tariffPlanId?: string
  resellerId?: string
  /** Destination server of a `change-server`, as the uuid of a server. */
  serverId?: string
}

/**
 * One page of the table: `GET /admin/subscriptions`.
 *
 * A plain read behind the admin session, so no antiforgery token - nothing is changed. The page,
 * the search, the three filters and the order are the server's because the pager draws a `total`
 * and the status is computed: a filter applied here would narrow the rows on screen while the
 * pager still counted everything, and the tag would be an answer the filter could not reproduce.
 */
export const getSubscriptions = ({
  page,
  pageSize,
  search,
  ownerId,
  creatorId,
  status,
  sortBy,
  sortOrder,
  signal,
}: {
  page: number
  pageSize: number
  search?: string
  ownerId?: string | null
  creatorId?: string | null
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
  signal?: AbortSignal
}): Promise<SubscriptionList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (ownerId) query.set('ownerId', ownerId)
  if (creatorId) query.set('creatorId', creatorId)
  if (status) query.set('status', status)

  return apiGet<SubscriptionList>(`/admin/subscriptions?${query.toString()}`, signal)
}

/** One subscription in full, for the edit form: `GET /admin/subscriptions/{id}`. */
export const getSubscription = (id: string, signal?: AbortSignal): Promise<SubscriptionDetail> =>
  apiGet<SubscriptionDetail>(`/admin/subscriptions/${encodeURIComponent(id)}`, signal)

/**
 * Issues a subscription: `POST /admin/subscriptions`, answered with `201 subscription_created`
 * and a `Location` naming it.
 *
 * A playlist id or MAC another subscription holds is `409 subscription_already_exists` with the
 * field named in `errors`, so the form shows it under the input rather than as a toast.
 *
 * `trialsEnabled` is the installation's own setting, read by the form from `GET /admin/settings`
 * and passed through to the body mapping: with trials off the create pins `isTrial: false`
 * rather than sending a flag the server would refuse.
 */
export const createSubscription = ({
  values,
  trialsEnabled,
  csrfToken,
}: {
  values: SubscriptionValues
  trialsEnabled?: boolean
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch('/admin/subscriptions', {
    method: 'POST',
    body: toCreateBody(values, { trialsEnabled }),
    csrfToken,
  })

/** Changes a subscription: `PATCH /admin/subscriptions/{id}`. */
export const updateSubscription = ({
  id,
  values,
  csrfToken,
}: {
  id: string
  values: SubscriptionValues
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/admin/subscriptions/${encodeURIComponent(id)}`, {
    method: 'PATCH',
    body: toUpdateBody(values),
    csrfToken,
  })

/** Deletes a subscription: `DELETE /admin/subscriptions/{id}`. */
export const deleteSubscription = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/admin/subscriptions/${encodeURIComponent(id)}`, { method: 'DELETE', csrfToken })

/**
 * The subset of a subscription a row strip may change in place.
 *
 * A strip edits one service and knows nothing about the rest of the row - the whitelists, the two
 * lock flags and the bouquet set are not on the list at all - so it sends only the field it
 * touched. `SubscriptionPatch` treats an absent property as "keep" and an empty string as "clear",
 * which is exactly the shape this needs and the reason it is a separate call rather than
 * `updateSubscription` with a reconstructed body: a reconstruction that guessed the fields it did
 * not know would clear them.
 */
export interface SubscriptionFieldPatch {
  playlistId?: string
  magMac?: string
  enigma2Mac?: string
}

/** Changes one service field of a subscription, leaving every other field as it is. */
export const patchSubscription = ({
  id,
  patch,
  csrfToken,
}: {
  id: string
  patch: SubscriptionFieldPatch
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/admin/subscriptions/${encodeURIComponent(id)}`, {
    method: 'PATCH',
    body: patch,
    csrfToken,
  })

/**
 * Mints a playlist id no subscription holds yet, without writing anything.
 *
 * A recorded departure from the REST shape of the resource: it is a POST because it mints a value
 * the create form and the regenerate action need to show before saving, and it writes no row. It
 * carries the antiforgery pair because it mints something the operator is about to store.
 */
export const generatePlaylistId = ({
  csrfToken,
}: {
  csrfToken: string | null
}): Promise<{ playlistId: string }> =>
  apiFetch('/admin/subscriptions/playlist-id', { method: 'POST', body: {}, csrfToken })

/**
 * Extends one subscription's period from its end by its plan's duration:
 * `POST /admin/subscriptions/{id}/prolong`, answered `200 subscription_prolonged`.
 *
 * A state transition rather than a field write, which is why it is its own endpoint: the new date
 * depends on the current one and the plan's length, and a PATCH would make the caller compute it.
 * A subscription with no plan is `400 validation_failed` naming the plan field.
 */
export const prolongSubscription = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/admin/subscriptions/${encodeURIComponent(id)}/prolong`, {
    method: 'POST',
    body: {},
    csrfToken,
  })

/** Runs one operation over a selection: `POST /admin/subscriptions/bulk`. */
export const bulkSubscriptions = ({
  payload,
  csrfToken,
}: {
  payload: BulkSubscriptionsPayload
  csrfToken: string | null
}): Promise<import('../../types').BulkOperationResponse> =>
  apiFetch('/admin/subscriptions/bulk', { method: 'POST', body: payload, csrfToken })

/**
 * Resets every active connection of one subscription:
 * `POST /admin/subscriptions/{id}/reset-connections`, answered `200 connections_reset` with
 * `{ code, message, resetCount }`. The write stamps `ended_at` on all live rows of the
 * subscription and cancels in-process relays, but leaves the subscription itself untouched.
 */
export const resetSubscriptionConnections = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<ResetSubscriptionConnections> =>
  apiFetch(`/admin/subscriptions/${encodeURIComponent(id)}/reset-connections`, {
    method: 'POST',
    body: {},
    csrfToken,
  })

/*
 * ---------------------------------------------------------------------------------------------
 * The reseller surface, beside the admin one.
 * ---------------------------------------------------------------------------------------------
 *
 * A reseller reaches `reseller/*` routes that are scoped to the token's subject by construction,
 * so these functions carry no `creatorId`/`resellerId` and the list takes an `ownerId` only (which
 * can narrow, never widen). The shapes are `ResellerSubscriptionItemResponse`,
 * `ResellerSubscriptionDetailResponse`, `ResellerSubscriptionOwnerResponse` and
 * `ResellerOwnerLookupResponse`; the create and patch bodies are the narrow field sets the
 * reseller contracts declare.
 *
 * The six actions a reseller bulk run accepts, as the body spells them. `change-tariff`,
 * `change-creator`, `delete` and `block-owner` are **absent on purpose** — the server refuses them
 * by name, and a menu item for one would be a button whose request cannot land.
 */
export type ResellerBulkAction =
  | 'prolong'
  | 'change-server'
  | 'clear-server'
  | 'delete-playlist'
  | 'delete-mag'
  | 'delete-enigma2'

/** The body a reseller bulk run sends: the action, the ids and the server a change names. */
export interface ResellerBulkPayload {
  action: ResellerBulkAction
  ids: string[]
  /** Destination server of a `change-server`, as the uuid of a server. */
  serverId?: string
}

/**
 * One page of the caller's own subscriptions: `GET /reseller/subscriptions`.
 *
 * The issuer is forced server-side, so there is no `creatorId` here even though the admin read
 * has one - a field the endpoint ignores would be a filter that looks like it narrows and does
 * not. The order fields are the same two the admin table offers.
 */
export const getResellerSubscriptions = ({
  page,
  pageSize,
  search,
  ownerId,
  status,
  sortBy,
  sortOrder,
  signal,
}: {
  page: number
  pageSize: number
  search?: string
  ownerId?: string | null
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
  signal?: AbortSignal
}): Promise<ResellerSubscriptionList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (ownerId) query.set('ownerId', ownerId)
  if (status) query.set('status', status)

  return apiGet<ResellerSubscriptionList>(`/reseller/subscriptions?${query.toString()}`, signal)
}

/** One of the caller's own subscriptions in full, for the edit form: `GET /reseller/subscriptions/{id}`. */
export const getResellerSubscription = (
  id: string,
  signal?: AbortSignal,
): Promise<ResellerSubscriptionDetail> =>
  apiGet<ResellerSubscriptionDetail>(`/reseller/subscriptions/${encodeURIComponent(id)}`, signal)

/**
 * The distinct owners of the caller's own subscriptions, for the filter:
 * `GET /reseller/subscriptions/owners`.
 *
 * The restriction is the whole point: the endpoint answers only owners of rows the caller issued,
 * so the filter cannot name an account whose rows would never appear.
 */
export const getResellerSubscriptionOwners = (
  signal?: AbortSignal,
): Promise<ResellerSubscriptionOwner[]> =>
  apiGet<ResellerSubscriptionOwner[]>('/reseller/subscriptions/owners', signal)

/**
 * Resolves a typed username as a possible owner: `GET /reseller/subscriptions/owners/lookup`.
 *
 * `found` is true only for the caller itself or a `Client`; every miss is `found: false` with no
 * identifier and no role. The lookup drives the form's state and nothing more - the create
 * re-resolves the name, so this is never the authority.
 */
export const lookupResellerOwner = (
  username: string,
  signal?: AbortSignal,
): Promise<ResellerOwnerLookup> =>
  apiGet<ResellerOwnerLookup>(
    `/reseller/subscriptions/owners/lookup?username=${encodeURIComponent(username)}`,
    signal,
  )

/** The value shape the reseller create form holds - only the fields a plan does not own. */
export interface ResellerSubscriptionValues {
  /** Login name of the account the subscription belongs to. */
  ownerUsername: string
  /** The tariff plan it is sold under. Required by the contract. */
  tariffPlanId: string | null
  /** The playlist service's identifier, or null to leave it off. */
  playlistId: string | null
  /** MAG device's MAC, or null. */
  magMac: string | null
  /** Enigma2 device's MAC, or null. */
  enigma2Mac: string | null
  /** Addresses it may be watched from. Empty means no restriction. */
  ipWhitelist: string[]
  /** User agents it may be watched with. Empty means no restriction. */
  userAgentWhitelist: string[]
  /** The preferred server it is placed on, or null for "any server". */
  preferredServerId: string | null
}

/**
 * The create body: the six own fields plus the owner name, and every plan-owned value left out.
 *
 * The server derives the expiry, the ceiling, the formats, the bouquets, the locks, the trial and
 * restream flags from the plan; sending any of them would be a body that contradicts the plan and
 * is not obeyed anyway.
 */
const toResellerCreateBody = (values: ResellerSubscriptionValues) => ({
  ownerUsername: (values.ownerUsername ?? '').trim(),
  tariffPlanId: values.tariffPlanId,
  playlistId: values.playlistId,
  magMac: values.magMac,
  enigma2Mac: values.enigma2Mac,
  ipWhitelist: values.ipWhitelist,
  userAgentWhitelist: values.userAgentWhitelist,
  preferredServerId: values.preferredServerId ?? null,
})

/**
 * Issues a subscription: `POST /reseller/subscriptions`, answered with `201 subscription_created`
 * and a `Location` naming it.
 *
 * `402 insufficient_credits` is its own refusal: the form disables submit before that when the
 * balance cannot pay, and the server remains the authority for the parallel case. A playlist id or
 * MAC another row holds is `409 subscription_already_exists` with the field named in `errors`.
 */
export const createResellerSubscription = ({
  values,
  csrfToken,
}: {
  values: ResellerSubscriptionValues
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch('/reseller/subscriptions', {
    method: 'POST',
    body: toResellerCreateBody(values),
    csrfToken,
  })

/** The fields a reseller patch may carry - the ones a plan does not own. */
export interface ResellerSubscriptionPatch {
  playlistId?: string
  magMac?: string
  enigma2Mac?: string
  ipWhitelist?: string[]
  userAgentWhitelist?: string[]
  preferredServerId?: string
  clearPreferredServer?: boolean
}

/**
 * Changes the fields a plan does not own: `PATCH /reseller/subscriptions/{id}`, answered
 * `200 subscription_updated`.
 *
 * An absent field is "keep", an empty string is "clear" - the contract's own sentinel, and the
 * reason this sends a patch rather than a reconstructed row. Nothing here can name the plan, the
 * owner or a plan-owned value; the server refuses a sent one by name.
 */
export const updateResellerSubscription = ({
  id,
  patch,
  csrfToken,
}: {
  id: string
  patch: ResellerSubscriptionPatch
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/reseller/subscriptions/${encodeURIComponent(id)}`, {
    method: 'PATCH',
    body: patch,
    csrfToken,
  })

/** Extends the caller's subscription from its end: `POST /reseller/subscriptions/{id}/prolong`. */
export const prolongResellerSubscription = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/reseller/subscriptions/${encodeURIComponent(id)}/prolong`, {
    method: 'POST',
    body: {},
    csrfToken,
  })

/**
 * Mints a playlist id no subscription holds yet: `POST /reseller/subscriptions/playlist-id`.
 *
 * A recorded departure, restated: it mints a value the form shows before saving and writes
 * nothing.
 */
export const generateResellerPlaylistId = ({
  csrfToken,
}: {
  csrfToken: string | null
}): Promise<{ playlistId: string }> =>
  apiFetch('/reseller/subscriptions/playlist-id', { method: 'POST', body: {}, csrfToken })

/** Runs one of the six allowed operations: `POST /reseller/subscriptions/bulk`. */
export const bulkResellerSubscriptions = ({
  payload,
  csrfToken,
}: {
  payload: ResellerBulkPayload
  csrfToken: string | null
}): Promise<ResellerBulkResponse> =>
  apiFetch('/reseller/subscriptions/bulk', { method: 'POST', body: payload, csrfToken })

/** Resets every active connection of one of the caller's own subscriptions: `POST .../reset-connections`. */
export const resetResellerSubscriptionConnections = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<ResetSubscriptionConnections> =>
  apiFetch(`/reseller/subscriptions/${encodeURIComponent(id)}/reset-connections`, {
    method: 'POST',
    body: {},
    csrfToken,
  })

/*
 * The client cabinet's reads and its two bounded writes, beside the admin and reseller ones.
 * The writes are the eight-field PATCH and the playlist-id mint POST below; there is no bulk,
 * prolong, delete or create.
 */

/** One page of the caller's own subscriptions: `GET /client/subscriptions`. */
export const getClientSubscriptions = ({
  page,
  pageSize,
  search,
  status,
  sortBy,
  sortOrder,
  signal,
}: {
  page: number
  pageSize: number
  search?: string
  status?: SubscriptionStatus | null
  sortBy: SubscriptionSortField
  sortOrder: SubscriptionSortOrder
  signal?: AbortSignal
}): Promise<ClientSubscriptionList> => {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    sortBy,
    sortOrder,
  })

  if (search) query.set('search', search)
  if (status) query.set('status', status)

  return apiGet<ClientSubscriptionList>(`/client/subscriptions?${query.toString()}`, signal)
}

/** One of the caller's own subscriptions in full: `GET /client/subscriptions/{id}`. */
export const getClientSubscription = (
  id: string,
  signal?: AbortSignal,
): Promise<ClientSubscriptionDetail> =>
  apiGet<ClientSubscriptionDetail>(`/client/subscriptions/${encodeURIComponent(id)}`, signal)

/**
 * Mints a fresh playlist id for the client's own subscription settings: `POST
 * /client/subscriptions/playlist-id`, answered `200 { playlistId }` and writing nothing.
 *
 * A recorded departure restated for the client: it mints a value rather than writing a
 * resource, because the settings screen shows the generated identifier and asks before replacing
 * the stored one. CSRF is minted at call time by `useWrite`.
 */
export const generateClientPlaylistId = ({
  csrfToken,
}: {
  csrfToken: string | null
}): Promise<{ playlistId: string }> =>
  apiFetch('/client/subscriptions/playlist-id', { method: 'POST', body: {}, csrfToken })

/**
 * Edits one or more of the eight fields a client may change on its own subscription:
 * `PATCH /client/subscriptions/{id}`. The body is built by `clientSubscriptionEdit.ts` and
 * carries only changed allowed fields; CSRF is minted at call time by `useWrite`.
 */
export const updateClientSubscription = ({
  id,
  patch,
  csrfToken,
}: {
  id: string
  patch: ClientSubscriptionUpdate
  csrfToken: string | null
}): Promise<MessageResponse> =>
  apiFetch(`/client/subscriptions/${encodeURIComponent(id)}`, {
    method: 'PATCH',
    body: patch,
    csrfToken,
  })

/** Resets every active connection of one of the caller's own subscriptions. */
export const resetClientSubscriptionConnections = ({
  id,
  csrfToken,
}: {
  id: string
  csrfToken: string | null
}): Promise<ResetSubscriptionConnections> =>
  apiFetch(`/client/subscriptions/${encodeURIComponent(id)}/reset-connections`, {
    method: 'POST',
    body: {},
    csrfToken,
  })
