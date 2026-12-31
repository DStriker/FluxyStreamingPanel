import {
  bulkResellerSubscriptions,
  bulkSubscriptions,
  createResellerSubscription,
  createSubscription,
  deleteSubscription,
  generateClientPlaylistId,
  generatePlaylistId,
  generateResellerPlaylistId,
  patchSubscription,
  prolongResellerSubscription,
  prolongSubscription,
  resetClientSubscriptionConnections,
  resetResellerSubscriptionConnections,
  resetSubscriptionConnections,
  updateClientSubscription,
  updateResellerSubscription,
  updateSubscription,
} from '../api'
import { useWrite } from '../../../hooks/useWrite'

/**
 * The subscriptions feature's writes: the create and the change the form sends, the delete the
 * table's row action sends, the playlist-id generator, and the run over a selection.
 *
 * Built on `useWrite` (`src/hooks/useWrite.ts`), so the antiforgery token is minted at call time
 * and the call sites hand over only the endpoint's own arguments.
 */

export const useCreateSubscription = () => useWrite(createSubscription)
export const useUpdateSubscription = () => useWrite(updateSubscription)
export const useDeleteSubscription = () => useWrite(deleteSubscription)
export const useBulkSubscriptions = () => useWrite(bulkSubscriptions)

/** Extends one subscription's period. The row action and the bulk `prolong` both answer it. */
export const useProlongSubscription = () => useWrite(prolongSubscription)

/** Resets every active connection of one admin-visible subscription, ending live rows. */
export const useResetSubscriptionConnections = () => useWrite(resetSubscriptionConnections)

/**
 * Changes one service field of a subscription.
 *
 * Separate from `useUpdateSubscription` because the two bodies are different requests: the form
 * sends the whole row it holds, and a row strip sends only the field it touched and leaves the
 * rest as they are.
 */
export const usePatchSubscription = () => useWrite(patchSubscription)

/**
 * Mints a playlist id the server considers unused.
 *
 * A write built on `useWrite` because it mints something the operator is about to store: it needs
 * the antiforgery pair, and caching it would hand the same id back after the operator asked for a
 * new one. Called from an effect on the create form and from the regenerate button.
 */
export const useGeneratePlaylistId = () => useWrite(generatePlaylistId)

/*
 * The reseller surface's writes, beside the admin ones: the create that spends the caller's
 * credit, the narrow patch, the prolong, the generator and the six-action bulk run. There is
 * deliberately no delete and no owner/plan change - the reseller patch contract has no member for
 * them, so a hook for one would be a request the server refuses by name.
 */

export const useCreateResellerSubscription = () => useWrite(createResellerSubscription)
export const useUpdateResellerSubscription = () => useWrite(updateResellerSubscription)
export const useProlongResellerSubscription = () => useWrite(prolongResellerSubscription)
export const useGenerateResellerPlaylistId = () => useWrite(generateResellerPlaylistId)
export const useBulkResellerSubscriptions = () => useWrite(bulkResellerSubscriptions)
export const useResetResellerSubscriptionConnections = () =>
  useWrite(resetResellerSubscriptionConnections)

/**
 * The client cabinet's bounded writes: the playlist-id mint POST and the eight-field PATCH.
 * These are the only two client mutation hooks; no create, delete, bulk or prolong hook exists.
 */
export const useGenerateClientPlaylistId = () => useWrite(generateClientPlaylistId)
export const useUpdateClientSubscription = () => useWrite(updateClientSubscription)
export const useResetClientSubscriptionConnections = () =>
  useWrite(resetClientSubscriptionConnections)
