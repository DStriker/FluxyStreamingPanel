/**
 * Relative expiry for the client cabinet, using `Intl.RelativeTimeFormat`.
 *
 * The backend sends ISO timestamps; the client shows "in 3 days" / "2 hours ago" beside the
 * absolute value where needed. `null` and unparseable values are answered as `null` so the
 * caller can draw its own "never expires" or dash wording rather than `Invalid Date`.
 *
 * Unit selection is deliberately coarse: the largest whole unit that fits, with months treated
 * as 30 days and years as 365, because this is a human-facing countdown rather than calendar
 * arithmetic. `numeric: 'auto'` gives the language's own "today"/"yesterday"/"now" wording.
 */
const DIVISIONS: readonly { unit: Intl.RelativeTimeFormatUnit; ms: number }[] = [
  { unit: 'year', ms: 365 * 24 * 60 * 60 * 1000 },
  { unit: 'month', ms: 30 * 24 * 60 * 60 * 1000 },
  { unit: 'week', ms: 7 * 24 * 60 * 60 * 1000 },
  { unit: 'day', ms: 24 * 60 * 60 * 1000 },
  { unit: 'hour', ms: 60 * 60 * 1000 },
  { unit: 'minute', ms: 60 * 1000 },
]

export function relativeExpiry(
  expireAt: string | null,
  now: number,
  locale: string,
): string | null {
  if (expireAt === null) return null

  const target = new Date(expireAt).getTime()
  if (Number.isNaN(target) || !Number.isFinite(now)) return null

  const diff = target - now
  const absolute = Math.abs(diff)
  const formatter = new Intl.RelativeTimeFormat(locale, { numeric: 'auto' })

  for (const division of DIVISIONS) {
    if (absolute >= division.ms) {
      const value = Math.round(diff / division.ms)
      return formatter.format(value === 0 ? 0 : value, division.unit)
    }
  }

  return formatter.format(Math.round(diff / 1000), 'second')
}
