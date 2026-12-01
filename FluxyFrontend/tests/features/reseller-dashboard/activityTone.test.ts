import { describe, expect, it } from 'vitest'
import { activityTone } from '../../../src/features/reseller-dashboard/activityTone'
import { RESELLER_ACTIVITY_RECORD_TYPES } from '../../../src/features/reseller-dashboard/recordTypes'

/**
 * The two row rules a static render cannot reach: a render lands before the first answer, so
 * no list row `render` ever runs - and the record-type vocabulary, which the tag's label is
 * built from and which `recordTypes.test.ts` checks against the locale bundles.
 */
describe('activityTone', () => {
  it('is green for an attempt that worked and red for a refusal', () => {
    expect(activityTone({ isSuccess: true })).toBe('success')
    // `'error'` is the red `Tag` status name; `'danger'` is a `Typography.Text` type and
    // would render a `Tag` with no colour class at all.
    expect(activityTone({ isSuccess: false })).toBe('error')
  })
})

describe('RESELLER_ACTIVITY_RECORD_TYPES', () => {
  it('names all ten wire values, in the server enum order', () => {
    expect([...RESELLER_ACTIVITY_RECORD_TYPES]).toEqual([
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
    ])
  })

  it('has no duplicates - a repeated value would draw one label twice', () => {
    expect(new Set(RESELLER_ACTIVITY_RECORD_TYPES).size).toBe(
      RESELLER_ACTIVITY_RECORD_TYPES.length,
    )
  })
})
