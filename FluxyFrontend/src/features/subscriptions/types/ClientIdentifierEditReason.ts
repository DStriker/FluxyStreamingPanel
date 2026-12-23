/**
 * Why a client may or may not replace one service identifier, as the server reports it.
 */
export type ClientIdentifierEditReason =
  | 'editable'
  | 'service_absent'
  | 'plan_missing'
  | 'plan_not_supported'
