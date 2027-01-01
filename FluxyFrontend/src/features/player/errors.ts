/**
 * Whether a subscription detail failure is the neutral 404 the role endpoints answer for a
 * foreign or missing row (`subscription_not_found` / generic `not_found`). Only that answer
 * may trigger the player's first-own-subscription fallback; permission, server and network
 * failures must stay visible and leave the deep-linked stream untouched.
 */
export const isNeutralSubscriptionNotFoundError = (error: unknown): boolean => {
  if (!error || typeof error !== 'object') return false
  const { status, code } = error as { status?: unknown; code?: unknown }

  return (
    status === 404 &&
    (code === 'subscription_not_found' || code === 'not_found')
  )
}
