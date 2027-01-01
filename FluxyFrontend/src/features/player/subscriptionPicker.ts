import type {
  PlayerRawSubscription,
  PlayerSubscription,
  PlayerSubscriptionList,
} from './types'

/** Whether a row carries the playlist id playback derives from. */
export const hasPlaylistId = (playlistId: string | null | undefined): boolean =>
  typeof playlistId === 'string' && playlistId.trim().length > 0

/** Maps one role-scoped subscription row to the minimal player shape. */
export const toPlayerSubscription = (raw: PlayerRawSubscription): PlayerSubscription => ({
  id: raw.id,
  playlistId: hasPlaylistId(raw.playlistId) ? raw.playlistId!.trim() : null,
  ownerName: raw.username?.trim() ? raw.username.trim() : null,
  planName: raw.tariffPlanName?.trim() ? raw.tariffPlanName.trim() : null,
  status: raw.status,
})

/** Maps one page of role rows to the player's picker page. */
export const mapSubscriptionPage = (page: {
  items: readonly PlayerRawSubscription[]
  total: number
  page: number
  pageSize: number
}): PlayerSubscriptionList => ({
  items: page.items.map(toPlayerSubscription),
  total: page.total,
  page: page.page,
  pageSize: page.pageSize,
})

/** The label the picker and context bar show for a subscription, without inventing fields. */
export const subscriptionLabel = (subscription: PlayerSubscription): string => {
  if (subscription.ownerName && subscription.planName) {
    return `${subscription.ownerName} — ${subscription.planName}`
  }

  return subscription.planName ?? subscription.ownerName ?? subscription.id
}
