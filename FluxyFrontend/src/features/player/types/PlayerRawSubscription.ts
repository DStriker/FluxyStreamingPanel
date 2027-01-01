import type PlayerSubscriptionStatus from './PlayerSubscriptionStatus'

/**
 * The minimal raw subscription fields the role endpoints share for the player's mapping.
 *
 * List rows and detail rows both answer these keys (the client detail omits `username`);
 * every other field on those contracts is deliberately ignored by the player.
 */
export default interface PlayerRawSubscription {
  id: string
  playlistId: string | null
  status: PlayerSubscriptionStatus
  tariffPlanName: string | null
  username?: string | null
}
