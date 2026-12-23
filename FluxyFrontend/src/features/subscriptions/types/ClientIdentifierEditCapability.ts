import type { ClientIdentifierEditReason } from './ClientIdentifierEditReason'

/**
 * The server-authoritative capability for one service identifier.
 */
export interface ClientIdentifierEditCapability {
  /** True only when the service is present, a plan is attached and the plan supports it. */
  editable: boolean
  /** Server reason; `editable` only when `editable` is true. */
  reason: ClientIdentifierEditReason
}
