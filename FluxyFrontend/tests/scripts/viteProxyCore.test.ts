import { describe, expect, it } from 'vitest'
import {
  BACKEND_AUTHORITY_PATHS,
  backendAuthorityHeaders,
  backendPathsFromConfig,
  backendProxyEntry,
  hasDedicatedCPortalProxy,
  isPlainPassThrough,
  proxyBypass,
  targetProtocolOf,
  usesBackendAuthority,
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

  it('routes every public prefix to the backend authority while leaving auth/admin/reseller/client on the frontend host', () => {
    const target = 'http://localhost:5159'
    expect(BACKEND_AUTHORITY_PATHS).toEqual([...PUBLIC_PREFIX_ALLOWLIST, '/c'])
    for (const prefix of PUBLIC_PREFIX_ALLOWLIST) {
      expect(usesBackendAuthority(prefix)).toBe(true)
      const entry = backendProxyEntry(prefix, target)
      expect(entry.target).toBe(target)
      expect(entry.changeOrigin).toBe(true)
      expect(entry.headers).toEqual({ 'X-Forwarded-Proto': 'http' })
    }
    expect(usesBackendAuthority('/c')).toBe(true)
    expect(backendAuthorityHeaders(target)).toEqual({ 'X-Forwarded-Proto': 'http' })

    for (const prefix of ['/auth', '/admin', '/reseller', '/client']) {
      expect(usesBackendAuthority(prefix)).toBe(false)
      const entry = backendProxyEntry(prefix, target)
      expect(entry.changeOrigin).toBeUndefined()
      expect(entry.headers).toEqual({ 'X-Forwarded-Proto': 'https' })
    }
  })

  it('follows the proxy target scheme for public forwarded proto so http targets never become https links', () => {
    expect(targetProtocolOf('http://localhost:5159')).toBe('http')
    expect(targetProtocolOf('https://localhost:7221')).toBe('https')
    expect(targetProtocolOf('not a url')).toBe('http')
    expect(backendProxyEntry('/playlist', 'http://localhost:5159').headers).toEqual({
      'X-Forwarded-Proto': 'http',
    })
    expect(backendProxyEntry('/playlist', 'https://localhost:7221').headers).toEqual({
      'X-Forwarded-Proto': 'https',
    })
    expect(backendProxyEntry('/admin', 'https://localhost:7221').headers).toEqual({
      'X-Forwarded-Proto': 'https',
    })
  })

  it('keeps the public pass-through bypass on public proxy entries and the accept split on shared prefixes', () => {
    const publicEntry = backendProxyEntry('/playlist', 'http://localhost:5159')
    expect(
      publicEntry.bypass({ headers: { accept: 'text/html' }, url: '/playlist/id' }),
    ).toBeUndefined()

    const adminEntry = backendProxyEntry('/admin', 'http://localhost:5159')
    expect(
      adminEntry.bypass({ headers: { accept: 'text/html' }, url: '/admin/dashboard' }),
    ).toBe('/admin/dashboard')
    expect(
      adminEntry.bypass({ headers: { accept: '*/*' }, url: '/admin/users' }),
    ).toBeUndefined()
  })
})
