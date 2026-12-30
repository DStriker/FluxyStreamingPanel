import { describe, expect, it } from 'vitest'
import {
  evaluateApiPaths,
  PUBLIC_PREFIX_ALLOWLIST,
  PUBLIC_PREFIX_RATIONALE,
} from '../../scripts/api-paths-audit-core.mjs'

/**
 * The API-path audit's two strict directions and the owner-approved public allowlist.
 */
describe('the API path audit', () => {
  it('passes when a used prefix is proxied', () => {
    const result = evaluateApiPaths({
      used: { '/admin': ['src/features/users/api.ts'] },
      proxied: ['/admin'],
      allowlist: [],
    })

    expect(result.failures).toBe(0)
    expect(result.lines.some((line) => line.startsWith('PASS  /admin is proxied'))).toBe(true)
  })

  it('fails when a proxied prefix is used by nothing and not allowlisted', () => {
    const result = evaluateApiPaths({
      used: { '/admin': ['src/features/users/api.ts'] },
      proxied: ['/admin', '/stale'],
      allowlist: [],
    })

    expect(result.failures).toBe(1)
    expect(result.lines.some((line) => line.startsWith('FAIL  /stale is proxied'))).toBe(true)
  })

  it('passes when a proxied prefix is allowlisted without an audited caller', () => {
    const result = evaluateApiPaths({
      used: { '/admin': ['src/features/users/api.ts'] },
      proxied: ['/admin', '/epg'],
      allowlist: ['/epg'],
    })

    expect(result.failures).toBe(0)
    expect(result.lines.some((line) => line.includes('/epg is proxied and allowlisted'))).toBe(true)
  })

  it('fails a used unproxied prefix even when it is allowlisted', () => {
    const result = evaluateApiPaths({
      used: { '/epg': ['src/features/epg/api.ts'] },
      proxied: [],
      allowlist: ['/epg'],
    })

    expect(result.failures).toBe(1)
    expect(result.lines.some((line) => line.startsWith('FAIL  /epg is requested but not proxied'))).toBe(
      true,
    )
  })

  it('covers every owner-approved planned public prefix exactly once', () => {
    expect([...PUBLIC_PREFIX_ALLOWLIST]).toEqual([
      '/epg',
      '/player_api',
      '/playlist',
      '/live',
      '/audio',
      '/vod',
      '/series',
      '/timeshift',
      '/portal',
    ])
    expect(new Set(PUBLIC_PREFIX_ALLOWLIST).size).toBe(PUBLIC_PREFIX_ALLOWLIST.length)
  })

  it('documents a rationale for every allowlist entry', () => {
    expect(Object.keys(PUBLIC_PREFIX_RATIONALE).sort()).toEqual([...PUBLIC_PREFIX_ALLOWLIST].sort())

    for (const prefix of PUBLIC_PREFIX_ALLOWLIST) {
      expect(PUBLIC_PREFIX_RATIONALE[prefix]?.length ?? 0).toBeGreaterThan(10)
    }
  })
})
