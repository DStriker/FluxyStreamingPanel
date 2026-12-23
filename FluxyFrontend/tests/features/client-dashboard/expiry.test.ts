import { describe, expect, it } from 'vitest'
import { relativeExpiry } from '../../../src/features/client-dashboard/expiry'

/**
 * The client's relative-expiry wording: null and invalid values are absent, and a valid expiry
 * uses `Intl.RelativeTimeFormat` with the largest whole unit that fits.
 */
describe('relativeExpiry', () => {
  const now = Date.parse('2026-06-01T12:00:00Z')

  it('answers null for never-expiring and unparseable values', () => {
    expect(relativeExpiry(null, now, 'en')).toBeNull()
    expect(relativeExpiry('not-a-date', now, 'en')).toBeNull()
  })

  it('formats the future and the past in English', () => {
    expect(relativeExpiry('2026-06-04T12:00:00Z', now, 'en')).toBe('in 3 days')
    expect(relativeExpiry('2026-06-01T10:00:00Z', now, 'en')).toBe('2 hours ago')
  })

  it('uses the page language for the sentence', () => {
    expect(relativeExpiry('2026-06-04T12:00:00Z', now, 'ru')).toBe('через 3 дня')
  })

  it('formats a still-close difference in seconds rather than hiding it', () => {
    expect(relativeExpiry('2026-06-01T12:00:00Z', now, 'en')).toBe('now')
    expect(relativeExpiry('2026-06-01T12:00:20Z', now, 'en')).toBe('in 20 seconds')
    expect(relativeExpiry('2026-06-01T12:01:00Z', now, 'en')).toBe('in 1 minute')
  })

  it('picks weeks and years from the largest fitting unit', () => {
    expect(relativeExpiry('2026-06-15T12:00:00Z', now, 'en')).toBe('in 2 weeks')
    expect(relativeExpiry('2027-06-01T12:00:00Z', now, 'en')).toBe('next year')
    expect(relativeExpiry('2026-05-31T12:00:00Z', now, 'en')).toBe('yesterday')
  })
})
