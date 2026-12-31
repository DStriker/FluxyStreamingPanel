/**
 * Why one public-API request was refused, as the endpoint spells it.
 *
 * The values are the server's `ApiRequestFailureReason` wire names
 * (`Fluxy.Core/Requests/Utils/ApiRequestFailureReasons.cs`), snake_case and parsed
 * case-insensitively as plain text on the way in; the original six stay first and the new
 * refusal reasons append after them. They are a union rather than `string` for
 * the reason every enum mirror here is: the filter picker builds the repeated `reasons`
 * parameter out of these values, and one bad element refuses the whole request with a 400
 * under that parameter's own name - so a typo has to be a compile error rather than a broken
 * screen.
 *
 * The numeric values behind them are schema (already written into rows) and are deliberately
 * not mirrored here: the frontend never sends or reads one.
 */
export type ApiRequestFailureReason =
  | 'unknown_id'
  | 'geo_ip_violation'
  | 'auth_failed'
  | 'too_many_connections'
  | 'subscription_expired'
  | 'user_blocked'
  | 'rate_limited'
  | 'blacklisted'
  | 'user_agent_required'
  | 'ip_restricted'
  | 'user_agent_restricted'
  | 'country_restricted'
  | 'isp_restricted'
  | 'stream_unavailable'
