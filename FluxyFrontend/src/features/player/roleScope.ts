import type { Role } from '../../types'

/**
 * The role-scoped paths the player's subscription picker and pages use.
 *
 * A reseller or client request must never name an admin endpoint or another account's
 * subscription rows; the table is the single place that decides which prefix a role may use.
 */
export const roleSubscriptionBasePath = (role: Role): string => {
  switch (role) {
    case 'Admin':
      return '/admin/subscriptions'
    case 'Reseller':
      return '/reseller/subscriptions'
    case 'Client':
    default:
      return '/client/subscriptions'
  }
}

/** The role's player route, derived from the same area the navigation uses. */
export const rolePlayerPath = (role: Role): string => {
  switch (role) {
    case 'Admin':
      return '/admin/player'
    case 'Reseller':
      return '/reseller/player'
    case 'Client':
    default:
      return '/client/player'
  }
}
