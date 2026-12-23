import type { ConnectionStreamKind } from './ConnectionStreamKind'

/**
 * One connection under the caller's own subscriptions, from `GET /client/connection-logs`.
 *
 * Owner id, login name, broadcast process id, stream id, server id, reseller id and subscription
 * owner fields are deliberately absent: the row is always the caller's own.
 */
export interface ClientConnectionLog {
  /** Identifier of the connection, as text. */
  id: string
  /** Identifier of the subscription it was made under, as text. */
  subscriptionId: string
  /** The medium the connection delivered. */
  streamKind: ConnectionStreamKind
  /** Name of the stream, or null when the row it named is gone. */
  streamTitle: string | null
  /** Name of the server that served the connection, or null. */
  serverName: string | null
  /** Address the session came from. */
  ip: string
  /** User agent the session presented, or null. */
  userAgent: string | null
  /** Upper-case ISO alpha-2 country of the address, or null. */
  countryCode: string | null
  /** Internet provider the address belongs to, or null. */
  isp: string | null
  /** When the session opened, as an ISO timestamp. */
  startedAt: string
  /** When it finished, or null while it is still live. */
  endedAt: string | null
}
