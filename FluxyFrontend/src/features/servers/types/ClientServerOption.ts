/**
 * One entry of the client's preferred-server picker, from `GET /client/servers/options`.
 *
 * The client endpoint exposes only the identifier and display name the Select needs - no
 * latency, address, port, status, credentials, internal flags or timeshift-only flag.
 */
export interface ClientServerOption {
  /** Identifier of the server, as text. */
  id: string
  /** Display name. */
  name: string
}
