import { describe, expect, it } from 'vitest'
import { expiryText } from '../../../src/features/reseller-dashboard/expiryText'
import { formatTimestamp } from '../../../src/utils/dateFormat'

/**
 * The expiry column's two branches, and the shared formatter's own fallbacks underneath it.
 *
 * A static render never draws a subscription row, so neither branch is reachable from
 * `probe:render`; `null` is also the one value a hand-written test has to state explicitly,
 * because it is a normal state rather than a missing field.
 */
describe('expiryText', () => {
  const never = 'never expires'

  it('answers the caller label for a subscription that never lapses', () => {
    expect(expiryText(null, never, 'en-US', 'UTC')).toBe(never)
  })

  it('formats a timestamp through the shared helper, in the page language and zone', () => {
    // The shared `formatTimestamp` prints a medium date and a medium time, 24- or 12-hour by
    // locale; the exact en-US/UTC reading is what keeps the zone and the locale honest.
    expect(expiryText('2026-12-31T23:59:00Z', never, 'en-US', 'UTC')).toBe(
      'Dec 31, 2026, 11:59:00 PM',
    )
  })

  it('reads the same instant differently in another zone', () => {
    // 23:59 UTC is already the next day in Moscow - the account's own zone is what the row
    // promises, not the browser's.
    expect(expiryText('2026-12-31T23:59:00Z', never, 'en-US', 'Europe/Moscow')).toContain(
      'Jan 1, 2027',
    )
  })

  it('follows the browser zone when no zone is given', () => {
    // The assertion is written against the shared helper rather than a literal reading,
    // because "the browser zone" is whatever this machine is set to - pinning a date here
    // would make the test a claim about the CI runner's clock, not about `expiryText`.
    expect(expiryText('2026-12-31T23:59:00Z', never, 'en-US')).toBe(
      formatTimestamp('2026-12-31T23:59:00Z', 'en-US', undefined),
    )
  })

  it('degrades to a dash for a value that is not a date, rather than printing Invalid Date', () => {
    expect(expiryText('not-a-date', never, 'en-US', 'UTC')).toBe('—')
  })

  it('falls back to the browser zone for a zone this ICU build does not carry', () => {
    // `formatTimestamp` falls back to the browser's own zone when the first formatter refuses
    // to build, so the answer is the same as leaving the zone out - which is the contract this
    // test pins without asserting what this machine's zone happens to be.
    expect(expiryText('2026-12-31T23:59:00Z', never, 'en-US', 'Mars/Olympus')).toBe(
      formatTimestamp('2026-12-31T23:59:00Z', 'en-US', undefined),
    )
  })
})
