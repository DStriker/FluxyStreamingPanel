import type PlayerSubscriptionStatus from './PlayerSubscriptionStatus'

/**
 * A role-scoped subscription as the player's picker and context bar read it.
 *
 * Only the fields the player needs travel: the row's identifier, its derived playlist id,
 * the owner (admin and reseller rows carry it; client rows belong to the caller), the plan
 * name and the computed status. The playlist id is always derived from a role-resolved row,
 * never from the address.
 */
export default interface PlayerSubscription {
  id: string
  playlistId: string | null
  ownerName: string | null
  planName: string | null
  status: PlayerSubscriptionStatus
}
