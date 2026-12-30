/**
 * Pure evaluation for the API-path audit, extracted from `api-paths-audit.mjs` so Vitest can
 * test the bidirectional rules without reading the filesystem.
 *
 * Two directions stay strict:
 * - a prefix an audited helper requests MUST be proxied (the allowlist never exempts it);
 * - a prefix the proxy knows MUST be requested by an audited helper or be explicitly
 *   allow-listed here.
 *
 * `PUBLIC_PREFIX_ALLOWLIST` is the one owner-approved list of intentional public/public-media
 * prefixes that have no SPA `apiFetch` consumer. Each phase adds only its own proxied prefix;
 * future phases add `/player_api`, `/playlist`, `/live` + `/audio` + `/vod` + `/series`,
 * `/timeshift` and `/portal` respectively. Media/download URLs built outside `apiFetch`
 * (anchor, `window.open`, video `src`) are covered by this allowlist rather than by new fetch
 * helpers.
 */

/**
 * Prefixes that are intentionally proxied (or planned to be proxied) without an audited SPA
 * `apiFetch` caller. Order mirrors the guard's public prefix list.
 *
 * Rationale per entry (owner-approved public surface, no browser `apiFetch` consumer):
 * - `/epg` — anonymous XMLTV guide fetched by player applications, not the SPA.
 * - `/player_api` — Player API (P1), consumed by external players.
 * - `/playlist` — generated M3U playlist URLs (P2), opened by players.
 * - `/live`, `/audio`, `/vod`, `/series` — public stream/download URLs (P3a), opened by players.
 * - `/timeshift` — public archive stream URLs (P3c), opened by players.
 * - `/portal` — Stalker portal (P4), requested by MAG devices.
 */
export const PUBLIC_PREFIX_ALLOWLIST = Object.freeze([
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

/**
 * The written rationale for every allowlist entry. Kept beside the list so a test can assert
 * that neither the entries nor their ownership explanation can disappear silently.
 */
export const PUBLIC_PREFIX_RATIONALE = Object.freeze({
  '/epg': 'Anonymous XMLTV guide consumed by player applications, not the SPA.',
  '/player_api': 'Public Player API (P1) consumed by external player applications.',
  '/playlist': 'Generated playlist download URLs (P2) opened by player applications.',
  '/live': 'Public live stream URLs (P3a) opened by player applications.',
  '/audio': 'Public audio stream URLs (P3a) opened by player applications.',
  '/vod': 'Public on-demand stream URLs (P3a) opened by player applications.',
  '/series': 'Public series episode stream URLs (P3a) opened by player applications.',
  '/timeshift': 'Public archive/timeshift stream URLs (P3c) opened by player applications.',
  '/portal': 'Stalker portal endpoints (P4) requested by MAG devices.',
})

/**
 * Evaluate both audit directions.
 *
 * @param {{
 *   used: Record<string, string[]>,
 *   proxied: Iterable<string>,
 *   allowlist?: readonly string[]
 * }} input
 * @returns {{ failures: number, lines: string[], usedCount: number }}
 */
export const evaluateApiPaths = ({ used, proxied, allowlist = PUBLIC_PREFIX_ALLOWLIST }) => {
  const proxiedSet = new Set(proxied)
  const allowSet = new Set(allowlist)
  const usedPrefixes = Object.keys(used)
  const lines = []
  let failures = 0

  for (const prefix of [...usedPrefixes].sort()) {
    const files = (used[prefix] ?? []).join(', ')

    if (proxiedSet.has(prefix)) {
      lines.push(`PASS  ${prefix} is proxied (used by ${files})`)
      continue
    }

    failures += 1
    lines.push(`FAIL  ${prefix} is requested but not proxied`)
    lines.push(`      used by ${files}`)
    lines.push(`      add '${prefix}' to backendPaths in vite.config.js`)
  }

  for (const prefix of [...proxiedSet].sort()) {
    if (Object.prototype.hasOwnProperty.call(used, prefix)) continue

    if (allowSet.has(prefix)) {
      lines.push(`PASS  ${prefix} is proxied and allowlisted as a public prefix`)
      continue
    }

    failures += 1
    lines.push(`FAIL  ${prefix} is proxied but requested by nothing`)
    lines.push(`      remove it from backendPaths in vite.config.js, or a new endpoint`)
    lines.push('      added under it would reach the SPA fallback with a 200')
  }

  return { failures, lines, usedCount: usedPrefixes.length }
}
