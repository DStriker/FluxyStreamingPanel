/**
 * Pure dev/preview proxy routing decisions, kept out of `vite.config.js` so Vitest can pin the
 * public pass-through rule without starting Vite.
 *
 * `/playlist`, `/live`, `/audio`, `/vod`, `/series`, `/timeshift` and `/portal` are public
 * download/stream/protocol prefixes with no SPA area under them. A browser navigation or player
 * opening one of those URLs may send `Accept: text/html`; the shared `wantsDocument` split would
 * otherwise bypass the proxy and answer with the SPA shell. They are therefore plain pass-throughs
 * in every environment, exactly as a production reverse proxy forwards them.
 *
 * `/c` (the copied Xtream_main portal frontend) is NOT a plain pass-through entry here: it has a
 * dedicated proxy entry in `vite.config.js` outside `backendPaths` with no Accept bypass, and it
 * is never part of `backendPaths` or the public-prefix allowlist. It shares the public prefixes'
 * backend-authority rule (`changeOrigin: true`, target scheme forwarded) so portal links built by
 * `/portal` point at the backend.
 */

import { PUBLIC_PREFIX_ALLOWLIST } from './api-paths-audit-core.mjs'

export const PLAIN_PASS_THROUGH_PATHS = Object.freeze([
  '/playlist',
  '/live',
  '/audio',
  '/vod',
  '/series',
  '/timeshift',
  '/portal',
])

/**
 * Prefixes whose proxied requests must present the backend target as the request authority so
 * generated public links (playlist `/live|/audio|/vod|/series` links, portal `create_link`)
 * point at the backend rather than at the Vite dev/preview origin. `/auth`, `/admin`,
 * `/reseller` and `/client` deliberately stay on the existing host/origin behaviour because
 * cookies, CSRF and same-origin checks depend on it. `/c` serves the portal static frontend
 * from the API and shares the backend-authority rule.
 */
export const BACKEND_AUTHORITY_PATHS = Object.freeze([...PUBLIC_PREFIX_ALLOWLIST, '/c'])

/** Whether a proxied prefix uses the backend target as its request authority. */
export const usesBackendAuthority = (prefix) => BACKEND_AUTHORITY_PATHS.includes(prefix)

/**
 * Scheme the proxy-to-backend hop uses for `X-Forwarded-Proto` on public prefixes. It follows
 * the configured proxy target (`VITE_API_PROXY_TARGET`, default `http://localhost:5159`), not
 * the browser-facing `https` scheme: if the backend trusts the loopback proxy, the public-link
 * authority resolver must read the backend hop scheme so generated links do not become
 * `https://localhost:5159` when the target is plain `http://localhost:5159`.
 */
export const targetProtocolOf = (target) => {
  try {
    return new URL(target).protocol === 'https:' ? 'https' : 'http'
  } catch {
    return 'http'
  }
}

/** Forwarded headers for a backend-authority proxy entry. */
export const backendAuthorityHeaders = (target) => ({
  'X-Forwarded-Proto': targetProtocolOf(target),
})

/** The Vite proxy entry for one `backendPaths` prefix. */
export const backendProxyEntry = (prefix, target) => ({
  target,
  ...(usesBackendAuthority(prefix) ? { changeOrigin: true } : {}),
  headers: usesBackendAuthority(prefix)
    ? backendAuthorityHeaders(target)
    : { 'X-Forwarded-Proto': 'https' },
  bypass: (request) => proxyBypass(prefix, request),
})

/** Whether a proxied backend prefix is a plain pass-through (no Accept split). */
export const isPlainPassThrough = (prefix) => PLAIN_PASS_THROUGH_PATHS.includes(prefix)

/** Whether a request asks for a browser document and should reach the SPA shell. */
export const wantsDocument = (request) => (request.headers?.accept ?? '').includes('text/html')

/** Reads the quoted `backendPaths` entries out of the Vite config source text. */
export const backendPathsFromConfig = (configSource) => {
  const match = configSource.match(/backendPaths\s*=\s*\[([^\]]*)\]/)
  if (match === null) return null
  return [...match[1].matchAll(/[`'"]([^`'"]+)[`'"]/g)].map(([, path]) => path)
}

/** Whether the Vite config declares the dedicated `/c` proxy entry outside backendPaths without bypass. */
export const hasDedicatedCPortalProxy = (configSource) => {
  const index = configSource.indexOf("'/c'")
  if (index < 0) return false
  const entry = configSource.slice(index)
  const close = entry.indexOf('}', 0)
  if (close < 0) return false
  const block = entry.slice(0, close)
  return block.includes('target') && !block.includes('bypass')
}

/**
 * The `bypass` answer for one proxy entry: undefined forwards to the backend, while a URL string
 * lets Vite's HTML fallback answer the SPA document.
 */
export const proxyBypass = (prefix, request) =>
  isPlainPassThrough(prefix)
    ? undefined
    : wantsDocument(request)
      ? (request.url ?? '/')
      : undefined
