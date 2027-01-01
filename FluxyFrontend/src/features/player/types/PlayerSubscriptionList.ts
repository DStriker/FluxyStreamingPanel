import type PlayerSubscription from './PlayerSubscription'

/**
 * One page of role-scoped subscriptions for the player's picker.
 */
export default interface PlayerSubscriptionList {
  items: PlayerSubscription[]
  total: number
  page: number
  pageSize: number
}
