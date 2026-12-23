/**
 * Pure usable-state presentation for the client cabinet.
 *
 * The backend is the authority for which rows are usable: `active` and `trial` are usable,
 * `blocked` and `expired` are not. The dashboard mirrors that rule only to pick the status
 * tag's tone and to assert the contract in a unit test; it never filters server-answered rows
 * on the client.
 */
export const CLIENT_USABLE_STATUSES = ['active', 'trial'] as const

/** Whether a computed state counts as usable for the client cabinet. */
export const isUsableStatus = (status: string): boolean =>
  status === 'active' || status === 'trial'

/** The tag colour for a client-facing computed state. */
export const clientStatusTone = (status: string): string => {
  switch (status) {
    case 'active':
      return 'green'
    case 'trial':
      return 'gold'
    case 'blocked':
    case 'expired':
      return 'red'
    default:
      return 'default'
  }
}
