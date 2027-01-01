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
 * is never part of `backendPaths` or the public-prefix allowlist.
 */

export const PLAIN_PASS_THROUGH_PATHS = Object.freeze([
  '/playlist',
  '/live',
  '/audio',
  '/vod',
  '/series',
  '/timeshift',
  '/portal',
])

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
