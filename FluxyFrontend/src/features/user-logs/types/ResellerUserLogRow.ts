import type { UserLogRecordType } from './UserLogRecordType'

/**
 * One entry of the reseller's own audit log, as `GET /reseller/user-logs` answers with it.
 *
 * The row is deliberately **narrower than the admin `UserLogRow`**: it describes an event about
 * the caller's own account and no other, so it carries no `accountId` and no `username` - there
 * is no second account to name - and `userAgent` stays server-side exactly as it does on the
 * admin row. What remains is the event, its outcome, the stored sentence and the network it
 * came from.
 *
 * `recordType` is the snake_case wire name, the same vocabulary the admin screen uses
 * (`USER_LOG_RECORD_TYPES`); a union rather than `string` so a typo is a compile error rather
 * than an option with no text.
 */
export interface ResellerUserLogRow {
  /** Identifier of the log entry, as text. */
  id: string
  /** Which kind of event this row records, as its wire name. */
  recordType: UserLogRecordType
  /** Whether the attempt ended successfully. */
  isSuccess: boolean
  /** English sentence describing the event, as the audit trail stores it. */
  description: string
  /** Address the event came from, or null. */
  ip: string | null
  /** Provider the address belonged to, or null. */
  isp: string | null
  /** Upper-case ISO 3166-1 alpha-2 country of the address, or null. */
  countryCode: string | null
  /** When the entry was written, as an ISO timestamp. */
  createdAt: string
}
