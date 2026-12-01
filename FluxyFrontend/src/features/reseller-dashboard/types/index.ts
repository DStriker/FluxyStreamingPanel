/**
 * The reseller dashboard's response contracts - the record-type vocabulary, one activity
 * entry, one subscription row and the whole snapshot - re-exported as types only so a
 * consumer names the folder rather than a file. `export type` because nothing here is a
 * runtime value: the record types a screen loops over live in `recordTypes.ts`.
 */
export type { ResellerActivityRecordType } from './ResellerActivityRecordType'
export type { ResellerDashboardActivityItem } from './ResellerDashboardActivityItem'
export type { ResellerDashboardSnapshot } from './ResellerDashboardSnapshot'
export type { ResellerDashboardSubscriptionItem } from './ResellerDashboardSubscriptionItem'
