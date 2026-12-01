import type { ResellerActivityRecordType } from './ResellerActivityRecordType'

/**
 * One recent entry of the reseller's own user log, as the dashboard's activity list draws it.
 *
 * `recordType` is the audit log's snake_case wire name, so the dashboard speaks the same
 * vocabulary as `admin/user-logs` and reuses its translated names. `description` is the
 * stored English sentence the write path recorded - it is the audit trail, not a rendering
 * of the reader's language - and the record-type tag is what is translated instead.
 *
 * The network an entry came from is deliberately absent from this contract: the preview draws
 * the event, its outcome and its sentence, and the full log is where the address lives.
 */
export interface ResellerDashboardActivityItem {
  /** Identifier of the log entry, as text. */
  id: string
  /** Which kind of event the entry records, as its wire name. */
  recordType: ResellerActivityRecordType
  /** Whether the attempt ended successfully. */
  isSuccess: boolean
  /** English sentence describing the event, as the audit trail stores it. */
  description: string
  /** When the entry was written, as an ISO timestamp. */
  createdAt: string
}
