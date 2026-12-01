import { formatTimestamp } from '../../utils/dateFormat'

/**
 * A subscription's expiry as the list row draws it: the localized moment, or the page's own
 * word for "never".
 *
 * `null` is a normal state and not a missing field - a subscription without an expiry never
 * lapses - so it answers the caller's label rather than a dash. Everything else is handed to
 * the shared `formatTimestamp` (locale + zone + the same two fallbacks every table uses), so
 * the dashboard is not a third copy of that formatter and a date that cannot be formatted
 * degrades exactly as it does everywhere else.
 *
 * `timeZone` is the account's chosen zone, read from `useProfile` by the page; `undefined`
 * follows the browser, which is what a null preference means anyway.
 */
export const expiryText = (
  expireAt: string | null,
  neverExpiresLabel: string,
  locale: string,
  timeZone?: string,
): string => (expireAt === null ? neverExpiresLabel : formatTimestamp(expireAt, locale, timeZone))
