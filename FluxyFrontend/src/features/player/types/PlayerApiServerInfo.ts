/**
 * One Player API server block: the installation facts a player reads for display.
 */
export default interface PlayerApiServerInfo {
  name: string
  host: string
  port: number
  timezone: string
}
