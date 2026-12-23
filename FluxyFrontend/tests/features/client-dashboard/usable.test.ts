import { describe, expect, it } from 'vitest'
import {
  CLIENT_USABLE_STATUSES,
  clientStatusTone,
  isUsableStatus,
} from '../../../src/features/client-dashboard/usable'

/**
 * The frontend's pure usable presentation mirrors the backend's rule: active and trial are
 * usable, blocked and expired are not.
 */
describe('client usable presentation', () => {
  it('accepts active and trial and rejects blocked and expired', () => {
    expect(CLIENT_USABLE_STATUSES).toEqual(['active', 'trial'])
    expect(isUsableStatus('active')).toBe(true)
    expect(isUsableStatus('trial')).toBe(true)
    expect(isUsableStatus('blocked')).toBe(false)
    expect(isUsableStatus('expired')).toBe(false)
    expect(isUsableStatus('unknown')).toBe(false)
  })

  it('gives each state its tag tone', () => {
    expect(clientStatusTone('active')).toBe('green')
    expect(clientStatusTone('trial')).toBe('gold')
    expect(clientStatusTone('blocked')).toBe('red')
    expect(clientStatusTone('expired')).toBe('red')
    expect(clientStatusTone('unknown')).toBe('default')
  })
})
