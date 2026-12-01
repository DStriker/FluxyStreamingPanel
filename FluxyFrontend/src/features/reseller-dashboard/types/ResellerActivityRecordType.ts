/**
 * Which kind of account event one activity row records, as the endpoint spells it.
 *
 * The ten values are the server's `UserLogRecordType` wire names
 * (`FluxyBackend/Fluxy.Core/Users/Utils/UserLogRecordTypes.cs`), snake_case and already sent
 * as plain text by the admin user log. They are copied here rather than imported from
 * `features/user-logs` because a feature imports neither another feature nor a page - the
 * one place a feature crosses that line is the deliberate exception documented in the tree,
 * and this is not it.
 *
 * The union matters for the same reason the user log's does: the tag's label is built from
 * the value through the shared `userLogs.types.*` vocabulary, so a renamed wire name has to
 * be a compile error here rather than a raw key on screen.
 */
export type ResellerActivityRecordType =
  | 'registration_submit'
  | 'registration_confirm'
  | 'login'
  | 'password_reset_request'
  | 'password_reset_confirm'
  | 'username_change'
  | 'email_change'
  | 'password_change'
  | 'login_guard_change'
  | 'logout'
