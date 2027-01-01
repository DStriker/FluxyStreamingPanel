import { describe, expect, it } from 'vitest'
import {
  backendPathsFromConfig,
  hasDedicatedCPortalProxy,
  isPlainPassThrough,
  proxyBypass,
  wantsDocument,
} from '../../scripts/vite-proxy-core.mjs'
import { PUBLIC_PREFIX_ALLOWLIST } from '../../scripts/api-paths-audit-core.mjs'

/**
 * The dev proxy's pass-through decision for public download/stream URLs.
 */
describe('the Vite proxy bypass', () => {
  it('passes public stream and download prefixes through even for Accept text/html', () => {
    for (const prefix of ['/playlist', '/live', '/audio', '/vod', '/series', '/timeshift', '/portal']) {
      expect(isPlainPassThrough(prefix)).toBe(true)
      expect(wantsDocument({ headers: { accept: 'text/html' } })).toBe(true)
      expect(
        proxyBypass(prefix, {
          headers: { accept: 'text/html' },
          url: `${prefix}/example`,
        }),
      ).toBeUndefined()
    }
  })

  it('keeps the Accept split for shared API/SPA prefixes', () => {
    expect(isPlainPassThrough('/admin')).toBe(false)
    expect(
      proxyBypass('/admin', {
        headers: { accept: 'text/html' },
        url: '/admin/dashboard',
      }),
    ).toBe('/admin/dashboard')
    expect(
      proxyBypass('/admin', {
        headers: { accept: '*/*' },
        url: '/admin/users',
      }),
    ).toBeUndefined()
    expect(
      proxyBypass('/client', {
        headers: { accept: 'application/json' },
        url: '/client/dashboard',
      }),
    ).toBeUndefined()
  })

  it('does not treat a sibling prefix as a pass-through', () => {
    expect(isPlainPassThrough('/lively')).toBe(false)
    expect(
      proxyBypass('/lively', {
        headers: { accept: 'text/html' },
        url: '/lively/channel',
      }),
    ).toBe('/lively/channel')
  })

  it('keeps /c out of the plain pass-through list, backendPaths and allowlist while proxying it', () => {
    expect(isPlainPassThrough('/c')).toBe(false)
    expect(PUBLIC_PREFIX_ALLOWLIST).not.toContain('/c')

    const sampleConfig = [
      "const backendPaths = ['/auth', '/portal']",
      "const proxy = { ...built, '/c': { target, headers: { 'X-Forwarded-Proto': 'https' } } }",
    ].join('\n')

    const backendPaths = backendPathsFromConfig(sampleConfig)
    expect(backendPaths).toEqual(['/auth', '/portal'])
    expect(backendPaths).not.toContain('/c')
    expect(hasDedicatedCPortalProxy(sampleConfig)).toBe(true)
    expect(
      hasDedicatedCPortalProxy("const proxy = { '/c': { target, bypass: () => '/c' } }"),
    ).toBe(false)
    expect(hasDedicatedCPortalProxy("const proxy = { '/portal': { target } }")).toBe(false)
  })
})
