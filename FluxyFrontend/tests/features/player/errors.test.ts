import { describe, expect, it } from 'vitest'
import { isNeutralSubscriptionNotFoundError } from '../../../src/features/player/errors'

describe('subscription detail error classification', () => {
  it('accepts only the neutral 404 not-found answers as a fallback trigger', () => {
    expect(
      isNeutralSubscriptionNotFoundError({ status: 404, code: 'subscription_not_found' }),
    ).toBe(true)
    expect(isNeutralSubscriptionNotFoundError({ status: 404, code: 'not_found' })).toBe(true)
  })

  it('rejects permission, server, network, non-neutral 404 and non-object errors', () => {
    expect(isNeutralSubscriptionNotFoundError({ status: 404, code: 'user_not_found' })).toBe(false)
    expect(isNeutralSubscriptionNotFoundError({ status: 403, code: 'permission_denied' })).toBe(false)
    expect(isNeutralSubscriptionNotFoundError({ status: 500, code: 'server_error' })).toBe(false)
    expect(isNeutralSubscriptionNotFoundError({ status: 0, code: 'network_error' })).toBe(false)
    expect(isNeutralSubscriptionNotFoundError(null)).toBe(false)
    expect(isNeutralSubscriptionNotFoundError('subscription_not_found')).toBe(false)
  })
})
