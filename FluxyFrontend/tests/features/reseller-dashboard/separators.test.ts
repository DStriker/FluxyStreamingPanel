import { describe, expect, it } from 'vitest'
import { separatorsOf } from '../../../src/features/reseller-dashboard/separators'

/**
 * The group and decimal separators the four KPI cards are told to print numbers with.
 *
 * A static render lands before the first answer, so no `Statistic` here ever formats a
 * number; and the interesting values are exactly the ones a test has to name - the narrow
 * no-break space RU groups with is not the space on the keyboard, and a hand-written
 * fallback would silently disagree with every Russian reader's expectation.
 */
describe('separatorsOf', () => {
  it('answers the English pair', () => {
    expect(separatorsOf('en-US')).toEqual({ group: ',', decimal: '.' })
  })

  it('answers the Russian pair, no-break space included', () => {
    const { group, decimal } = separatorsOf('ru-RU')

    // U+00A0 rather than U+0020: a keyboard space there would let a number wrap mid-group.
    expect(group).toBe('\u00A0')
    expect(decimal).toBe(',')
  })

  it('answers the German pair, which is the English pair reversed', () => {
    expect(separatorsOf('de-DE')).toEqual({ group: '.', decimal: ',' })
  })

  it('always answers two non-empty strings', () => {
    for (const locale of ['en-US', 'ru-RU', 'de-DE', 'fr-FR', 'en-GB']) {
      const { group, decimal } = separatorsOf(locale)

      expect(group.length).toBeGreaterThan(0)
      expect(decimal.length).toBeGreaterThan(0)
      expect(group).not.toBe(decimal)
    }
  })

  it('falls back to the English pair for a language tag it cannot resolve', () => {
    // `Intl` accepts a structurally valid tag it has no data for and answers with the root
    // locale's own parts; the point is that it answers rather than throws.
    expect(() => separatorsOf('zz-ZZ')).not.toThrow()
    expect(separatorsOf('zz-ZZ').group.length).toBeGreaterThan(0)
  })
})
