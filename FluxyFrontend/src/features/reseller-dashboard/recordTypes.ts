import type { ResellerActivityRecordType } from './types'

/**
 * The ten record types, as a runtime list.
 *
 * It lives at the feature root rather than in `types/` for the same reason
 * `USER_LOG_RECORD_TYPES` does: `types/` and its barrel are type-only, so a value there would
 * erase to nothing at the call site that needs it. That call site is the unit test that
 * proves every wire name has a `userLogs.types.<name>` label in both locale bundles - and any
 * future picker over the same vocabulary.
 *
 * The order is the server's enum order, which is also the order a reader meets the events in
 * an account's life: registration, sign-in, resets, changes, sign-out.
 */
export const RESELLER_ACTIVITY_RECORD_TYPES: readonly ResellerActivityRecordType[] = [
  'registration_submit',
  'registration_confirm',
  'login',
  'password_reset_request',
  'password_reset_confirm',
  'username_change',
  'email_change',
  'password_change',
  'login_guard_change',
  'logout',
]
