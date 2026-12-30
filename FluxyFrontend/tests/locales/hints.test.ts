import { describe, expect, it } from 'vitest'
import en from '../../src/locales/en'
import ru from '../../src/locales/ru'

/**
 * Locale hints for the enforced subscription restrictions, first-resolved country/provider
 * pins and the deferred STB lock, plus the refusal-reason labels.
 */
describe('public access locale hints', () => {
  it('describes first-resolved country and provider semantics without owner geography', () => {
    for (const bundle of [en, ru]) {
      expect(bundle.subscriptionsForm.countryLockHint).toMatch(/первом успешном|first successful/i)
      expect(bundle.subscriptionsForm.ispLockHint).toMatch(/первом успешном|first successful/i)
      expect(bundle.subscriptionsForm.countryLockHint).not.toMatch(/владельца|owner/i)
      expect(bundle.subscriptionsForm.ispLockHint).not.toMatch(/владельца|owner/i)
    }
  })

  it('describes IsStbLock as deferred to the MAG portal (P4)', () => {
    for (const bundle of [en, ru]) {
      expect(bundle.subscriptionsForm.stbLockHint).toMatch(/P4/)
      expect(bundle.subscriptionsForm.stbLockHint).toMatch(/MAG|портал/i)
    }
  })

  it('describes the user-agent allowlist as case-insensitive full-string matching', () => {
    expect(en.subscriptionsForm.userAgentWhitelistHint).toMatch(/whole strings, case-insensitively/i)
    expect(ru.subscriptionsForm.userAgentWhitelistHint).toMatch(/целиком без учёта регистра/i)
  })

  it('describes the client provider lock hint in both bundles', () => {
    expect(en.clientSubscriptions.providerLockHint).toMatch(/first successful public request/i)
    expect(ru.clientSubscriptions.providerLockHint).toMatch(/первом успешном публичном запросе/i)
  })

  it('labels every refusal reason in both bundles', () => {
    const reasons = [
      'unknown_id',
      'geo_ip_violation',
      'auth_failed',
      'too_many_connections',
      'subscription_expired',
      'user_blocked',
      'rate_limited',
      'blacklisted',
      'user_agent_required',
      'ip_restricted',
      'user_agent_restricted',
      'country_restricted',
      'isp_restricted',
    ] as const

    for (const reason of reasons) {
      expect(en.apiRequestFailures.reasons[reason]).toBeTruthy()
      expect(ru.apiRequestFailures.reasons[reason]).toBeTruthy()
    }
  })

  it('labels temporary ban and expiry columns in both bundles', () => {
    expect(en.blacklists.columns.expiresAt).toBeTruthy()
    expect(ru.blacklists.columns.expiresAt).toBeTruthy()
    expect(en.blacklists.temporaryBan).toBeTruthy()
    expect(ru.blacklists.temporaryBan).toBeTruthy()
    expect(en.blacklists.manualEntry).toBeTruthy()
    expect(ru.blacklists.manualEntry).toBeTruthy()
  })
})
