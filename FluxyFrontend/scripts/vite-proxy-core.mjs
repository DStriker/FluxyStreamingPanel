/**
 * Pure dev/preview proxy routing decisions, kept out of `vite.config.js` so Vitest can pin the
 * public pass-through rule without starting Vite.
 *
 * `/playlist`, `/live`, `/audio`, `/vod`, `/series` and `/timeshift` are public download/stream
 * prefixes with no SPA area under them. A browser navigation or player opening one of those URLs
 * may send `Accept: text/html`; the shared `wantsDocument` split would otherwise bypass the proxy
 * and answer with the SPA shell. They are therefore plain pass-throughs in every environment,
 * exactly as a production reverse proxy forwards them.
 */

export const PLAIN_PASS_THROUGH_PATHS = Object.freeze([
  '/playlist',
  '/live',
  '/audio',
  '/vod',
  '/series',
  '/timeshift',
])

/** Whether a proxied backend prefix is a plain pass-through (no Accept split). */
export const isPlainPassThrough = (prefix) => PLAIN_PASS_THROUGH_PATHS.includes(prefix)

/** Whether a request asks for a browser document and should reach the SPA shell. */
export const wantsDocument = (request) => (request.headers?.accept ?? '').includes('text/html')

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
