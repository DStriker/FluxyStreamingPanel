import { describe, expect, it } from 'vitest'
import {
  buildClientSubscriptionUpdate,
  clientAllowlistErrorKey,
  clientIdentifierCapability,
  clientIdentifierErrorKey,
  clientIdentifierReasonKey,
  isClientIdentifierEditable,
  normalizeClientAllowlistEntries,
} from '../../../src/features/subscriptions/clientSubscriptionEdit'
import type {
  ClientIdentifierEditing,
  ClientSubscriptionDetail,
} from '../../../src/features/subscriptions/types'

const playlistA = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
const playlistB = 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb'
const serverA = '11111111-1111-1111-1111-111111111111'
const serverB = '22222222-2222-2222-2222-222222222222'

const editing: ClientIdentifierEditing = {
  playlist: { editable: true, reason: 'editable' },
  mag: { editable: false, reason: 'plan_not_supported' },
  enigma2: { editable: false, reason: 'service_absent' },
}

const current: Pick<
  ClientSubscriptionDetail,
  | 'playlistId'
  | 'magMac'
  | 'enigma2Mac'
  | 'ipWhitelist'
  | 'userAgentWhitelist'
  | 'preferredServerId'
  | 'isIspLock'
> = {
  playlistId: playlistA,
  magMac: 'AA:BB:CC:DD:EE:01',
  enigma2Mac: '11:22:33:44:55:01',
  ipWhitelist: ['10.0.0.0/24'],
  userAgentWhitelist: ['Agent/1'],
  preferredServerId: serverA,
  isIspLock: false,
}

describe('client subscription edit helpers', () => {
  it('maps capabilities to the right server reason label and edit state', () => {
    expect(clientIdentifierCapability(editing, 'playlistId')).toBe(editing.playlist)
    expect(clientIdentifierCapability(editing, 'magMac')).toBe(editing.mag)
    expect(clientIdentifierCapability(editing, 'enigma2Mac')).toBe(editing.enigma2)

    expect(isClientIdentifierEditable(editing.playlist)).toBe(true)
    expect(isClientIdentifierEditable(editing.mag)).toBe(false)
    expect(isClientIdentifierEditable({ editable: true, reason: 'plan_missing' })).toBe(false)

    expect(clientIdentifierReasonKey('plan_missing')).toBe(
      'clientSubscriptionEdit.reasons.plan_missing',
    )
    expect(clientIdentifierReasonKey('plan_not_supported')).toBe(
      'clientSubscriptionEdit.reasons.plan_not_supported',
    )
  })

  it('validates identifiers on submit shape and refuses blank values', () => {
    expect(clientIdentifierErrorKey('playlistId', '')).toBe('clientSubscriptionEdit.required')
    expect(clientIdentifierErrorKey('playlistId', '   ')).toBe(
      'clientSubscriptionEdit.required',
    )
    expect(clientIdentifierErrorKey('playlistId', 'A'.repeat(32))).toBe(
      'clientSubscriptionEdit.playlistInvalid',
    )
    expect(clientIdentifierErrorKey('playlistId', playlistA)).toBeNull()

    expect(clientIdentifierErrorKey('magMac', '')).toBe('clientSubscriptionEdit.required')
    expect(clientIdentifierErrorKey('magMac', 'not-a-mac')).toBe(
      'clientSubscriptionEdit.macInvalid',
    )
    expect(clientIdentifierErrorKey('magMac', 'aa-bb-cc-dd-ee-ff')).toBeNull()
    expect(clientIdentifierErrorKey('enigma2Mac', '11:22:33:44:55:66')).toBeNull()
  })

  it('validates allowlist entries and limits while allowing the empty clear', () => {
    expect(clientAllowlistErrorKey('ip', [])).toBeNull()
    expect(clientAllowlistErrorKey('ip', ['203.0.113.5', '2001:db8::/32'])).toBeNull()
    expect(clientAllowlistErrorKey('ip', ['not-an-ip'])).toBe(
      'clientSubscriptionEdit.ipInvalid',
    )
    expect(
      clientAllowlistErrorKey(
        'ip',
        Array.from({ length: 21 }, (_, index) => `203.0.113.${index + 1}`),
      ),
    ).toBe('clientSubscriptionEdit.ipTooMany')

    expect(clientAllowlistErrorKey('userAgent', [])).toBeNull()
    expect(clientAllowlistErrorKey('userAgent', ['Agent/1'])).toBeNull()
    expect(clientAllowlistErrorKey('userAgent', ['a'.repeat(201)])).toBe(
      'clientSubscriptionEdit.userAgentInvalid',
    )
    expect(
      clientAllowlistErrorKey(
        'userAgent',
        Array.from({ length: 21 }, (_, index) => `Agent/${index + 1}`),
      ),
    ).toBe('clientSubscriptionEdit.userAgentTooMany')
  })

  it('normalizes allowlist entries by trimming, dropping blanks and de-duplicating', () => {
    expect(
      normalizeClientAllowlistEntries([' 10.0.0.0/24 ', '', '   ', '10.0.0.0/24', '2']),
    ).toEqual(['10.0.0.0/24', '2'])
  })

  it('builds a body with only the changed allowed fields and ignores forbidden extras', () => {
    const patch = buildClientSubscriptionUpdate(current, {
      playlistId: ` ${playlistB} `,
      magMac: 'AA:BB:CC:DD:EE:01',
      ipWhitelist: [],
      userAgentWhitelist: [' Agent/1 '],
      tariffPlanId: 'forbidden',
      plan: 'forbidden',
      ownerId: 'forbidden',
      expireAt: '2030-01-01',
      status: 'blocked',
      credits: 999,
    })

    expect(patch).toEqual({ playlistId: playlistB, ipWhitelist: [] })
    expect(Object.keys(patch ?? {})).toEqual(['playlistId', 'ipWhitelist'])
  })

  it('returns null when the proposed values are unchanged and never emits blank identifiers', () => {
    expect(
      buildClientSubscriptionUpdate(current, {
        playlistId: playlistA,
        magMac: 'AA:BB:CC:DD:EE:01',
        enigma2Mac: '11:22:33:44:55:01',
        ipWhitelist: ['10.0.0.0/24'],
        userAgentWhitelist: ['Agent/1'],
        preferredServerId: serverA,
        isIspLock: false,
      }),
    ).toBeNull()

    expect(buildClientSubscriptionUpdate(current, { playlistId: '   ' })).toBeNull()
    expect(buildClientSubscriptionUpdate(current, {})).toBeNull()
    expect(buildClientSubscriptionUpdate(current, { ipWhitelist: [' 10.0.0.0/24 '] })).toBeNull()
    expect(buildClientSubscriptionUpdate(current, { preferredServerId: serverA })).toBeNull()
    expect(buildClientSubscriptionUpdate(current, { preferredServerId: '   ' })).toBeNull()
    expect(buildClientSubscriptionUpdate(current, { clearPreferredServer: false })).toBeNull()
    expect(buildClientSubscriptionUpdate(current, { isIspLock: false })).toBeNull()
  })

  it('adds changed preferred server and provider lock while ignoring forbidden lock fields', () => {
    const patch = buildClientSubscriptionUpdate(current, {
      preferredServerId: ` ${serverB} `,
      isIspLock: true,
      isCountryLock: true,
      isStbLock: false,
      preferredServerName: 'forbidden',
      plan: 'forbidden',
    })

    expect(patch).toEqual({ preferredServerId: serverB, isIspLock: true })
    expect(Object.keys(patch ?? {})).toEqual(['preferredServerId', 'isIspLock'])
  })

  it('maps clearing a set preferred server to clearPreferredServer and never emits set and clear together', () => {
    expect(buildClientSubscriptionUpdate(current, { preferredServerId: null })).toEqual({
      clearPreferredServer: true,
    })
    expect(buildClientSubscriptionUpdate(current, { clearPreferredServer: true })).toEqual({
      clearPreferredServer: true,
    })
    expect(buildClientSubscriptionUpdate(current, { preferredServerId: '', clearPreferredServer: true })).toEqual({
      clearPreferredServer: true,
    })

    // A supplied server id wins in the builder and never travels beside clearPreferredServer.
    expect(
      buildClientSubscriptionUpdate(current, {
        preferredServerId: serverB,
        clearPreferredServer: true,
      }),
    ).toEqual({ preferredServerId: serverB })

    const withoutServer = { ...current, preferredServerId: null, isIspLock: true }
    expect(buildClientSubscriptionUpdate(withoutServer, { preferredServerId: null })).toBeNull()
    expect(buildClientSubscriptionUpdate(withoutServer, { clearPreferredServer: true })).toBeNull()
    expect(buildClientSubscriptionUpdate(withoutServer, { isIspLock: true })).toBeNull()
    expect(buildClientSubscriptionUpdate(withoutServer, { preferredServerId: serverA })).toEqual({
      preferredServerId: serverA,
    })
  })

  it('sends every changed identifier and allowlist field when each differs from the stored value', () => {
    const patch = buildClientSubscriptionUpdate(current, {
      playlistId: playlistB,
      magMac: 'aa-bb-cc-dd-ee-02',
      enigma2Mac: '11-22-33-44-55-02',
      ipWhitelist: [' 203.0.113.7 ', '203.0.113.7'],
      userAgentWhitelist: ['Agent/2'],
    })

    expect(patch).toEqual({
      playlistId: playlistB,
      magMac: 'aa-bb-cc-dd-ee-02',
      enigma2Mac: '11-22-33-44-55-02',
      ipWhitelist: ['203.0.113.7'],
      userAgentWhitelist: ['Agent/2'],
    })
  })
})
