/**
 * One of the caller's newest connections in the client dashboard preview.
 *
 * Server, address, user agent, country, provider and process identifiers are deliberately absent:
 * the preview names what was watched and when.
 */
export interface ClientDashboardRecentConnection {
  /** Identifier of the connection. */
  id: string
  /** Identifier of the subscription it was made under. */
  subscriptionId: string
  /** The medium: video or audio. */
  streamKind: 'video' | 'audio'
  /** Name of the stream, or null when the row it named is gone. */
  streamTitle: string | null
  /** When the session opened, as an ISO timestamp. */
  startedAt: string
  /** When it finished, or null while it is still live. */
  endedAt: string | null
}
