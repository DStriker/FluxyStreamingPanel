import type PlayerApiServerInfo from './PlayerApiServerInfo'
import type PlayerApiSubscriptionInfo from './PlayerApiSubscriptionInfo'

/**
 * The Player API base info for one playlist id: `GET /player_api/{playlistId}`.
 */
export default interface PlayerApiBaseInfo {
  server: PlayerApiServerInfo
  subscription: PlayerApiSubscriptionInfo
}
