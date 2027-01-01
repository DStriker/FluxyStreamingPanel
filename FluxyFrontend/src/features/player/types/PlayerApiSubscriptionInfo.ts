import type PlayerSubscriptionStatus from './PlayerSubscriptionStatus'

/**
 * The subscription block of the Player API base info.
 */
export default interface PlayerApiSubscriptionInfo {
  playlist_id: string
  tariff_plan: string | null
  status: PlayerSubscriptionStatus
  expiration_date: string | null
  is_trial: boolean
  max_connections: number | null
  active_connections: number
  allowed_output_formats: string[]
}
