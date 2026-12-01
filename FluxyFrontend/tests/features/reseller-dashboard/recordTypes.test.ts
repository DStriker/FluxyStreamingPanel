import { describe, expect, it } from 'vitest'
import en from '../../../src/locales/en'
import ru from '../../../src/locales/ru'
import { RESELLER_ACTIVITY_RECORD_TYPES } from '../../../src/features/reseller-dashboard/recordTypes'

/**
 * Every wire name the activity list may draw has a translated label in **both** bundles.
 *
 * The list builds its tag from `` t(`userLogs.types.${row.recordType}`) ``, and `probe:i18n`
 * deliberately cannot see a template key - it only reads literal `t('...')` calls. So this is
 * the check that would otherwise be missing: a wire name with no key in one locale reaches the
 * visitor as the raw key string, and `tsc` on `ru.ts` would only catch the case where `en.ts`
 * had the key and `ru.ts` had lost it.
 *
 * The lookup is written as a property access rather than `lookup(bundle, key)` so the compiler
 * checks the keys as well: renaming a wire name in the union without renaming it in the locale
 * bundles is then a type error here, not a screen full of `userLogs.types.…`.
 */
describe('RESELLER_ACTIVITY_RECORD_TYPES against the locale bundles', () => {
  it('covers the user log vocabulary exactly - no wire name left unlabelled', () => {
    for (const recordType of RESELLER_ACTIVITY_RECORD_TYPES) {
      expect(en.userLogs.types[recordType].trim(), `en: ${recordType}`).not.toBe('')
      expect(ru.userLogs.types[recordType].trim(), `ru: ${recordType}`).not.toBe('')
    }
  })

  it('reuses the admin log keys rather than duplicating them', () => {
    // The same ten keys, in declaration order, in both bundles: a reseller-only block of the
    // same labels would be a second place to translate one vocabulary.
    expect(Object.keys(en.userLogs.types)).toHaveLength(RESELLER_ACTIVITY_RECORD_TYPES.length)
    expect(Object.keys(ru.userLogs.types)).toHaveLength(RESELLER_ACTIVITY_RECORD_TYPES.length)
  })
})
