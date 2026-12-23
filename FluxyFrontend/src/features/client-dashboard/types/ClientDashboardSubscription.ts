/**
 * One subscription in the client dashboard's expiry preview.
 *
 * Only the client-safe fields the dashboard card draws: the plan name, the expiry, the computed
 * state, the live count, the ceiling and the services the row actually carries. No owner, issuer,
 * raw identifiers, locks, plan identity, cost or credentials.
 */
export interface ClientDashboardSubscription {
  /** Identifier of the subscription, used only for the row's own links. */
  id: string
  /** Name of the attached tariff plan, or null when none is attached. */
  tariffPlanName: string | null
  /** When it lapses, or null for "never expires". */
  expireAt: string | null
  /** Computed state the row is in. */
  status: 'active' | 'trial' | 'blocked' | 'expired'
  /** How many connections are running right now. */
  activeConnectionCount: number
  /** Effective connection ceiling, or null for unlimited. */
  maxConnections: number | null
  /** The services the subscription actually carries, in the backend's stable order. */
  services: ('playlist' | 'mag' | 'enigma2')[]
}
