/**
 * The only eight fields a client update body may carry.
 *
 * A field is omitted when unchanged; identifiers are never sent blank, the preferred server is
 * either set by id or cleared by its flag (never both), and no other field can be represented
 * by this type. Constructed only through `clientSubscriptionEdit.ts`.
 */
export interface ClientSubscriptionUpdate {
  /** Replacement playlist id, sent only when changed. */
  playlistId?: string
  /** Replacement MAG MAC, sent only when changed. */
  magMac?: string
  /** Replacement Enigma2 MAC, sent only when changed. */
  enigma2Mac?: string
  /** Replacement IP/CIDR allowlist, empty to clear, omitted to keep. */
  ipWhitelist?: string[]
  /** Replacement user-agent allowlist, empty to clear, omitted to keep. */
  userAgentWhitelist?: string[]
  /** Preferred server to attach, sent only when changed. */
  preferredServerId?: string
  /** True to clear the preferred server, sent only when it was set and is being cleared. */
  clearPreferredServer?: boolean
  /** Provider-lock flag, sent only when changed. */
  isIspLock?: boolean
}
