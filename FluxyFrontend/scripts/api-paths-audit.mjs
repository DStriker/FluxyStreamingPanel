/**
 * Every API path this application requests, checked against the prefixes the dev server
 * proxies to the backend.
 *
 * Like `probe:i18n`, this one needs no backend and no browser: it reads every feature's
 * `api.ts`, plus `src/utils/csrf.ts` and `src/utils/http.ts`, from disk, takes the first
 * segment of every path a request is made with, and compares that set with `backendPaths`
 * in `vite.config.js`.
 *
 * It exists because the failure it catches is silent twice over. An endpoint outside every
 * proxied prefix is answered by Vite's own HTML fallback with a **200**: `res.ok` is true,
 * the JSON parse fails, and the call reads as a broken server rather than as a miss - and
 * when the same mistake happened once before, it surfaced much later as `csrf_invalid`,
 * because `getCsrfToken` treats any failure as "no token". Nothing in either symptom names
 * the prefix as the problem. The `backendPaths` comment in `vite.config.js` states the rule;
 * this is the part that checks it.
 *
 * Both directions are audited through the pure `evaluateApiPaths` in
 * `scripts/api-paths-audit-core.mjs` (tested by `tests/scripts/apiPathsAudit.test.ts`):
 * - a prefix an audited request uses must be proxied - the public allowlist never exempts it;
 * - a proxied prefix must be requested by an audited helper OR be in the owner-approved
 *   `PUBLIC_PREFIX_ALLOWLIST` (public prefixes/media URLs with no SPA `apiFetch` consumer).
 * See `docs/probes.md` for the allowlist ownership and the future-phase protocol.
 *
 * **Run it as `npm run probe:paths`, from the package root.** The files are read relative
 * to the working directory, so a run from anywhere else finds no sources; that case is a
 * FAIL rather than an empty pass, for the reason `probe:i18n` gives about its own guard.
 */
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { evaluateApiPaths, PUBLIC_PREFIX_ALLOWLIST } from './api-paths-audit-core.mjs'
import {
  backendPathsFromConfig,
  hasDedicatedCPortalProxy,
  PLAIN_PASS_THROUGH_PATHS,
} from './vite-proxy-core.mjs'

/**
 * Every feature's endpoint module, plus the two files outside them that make requests.
 * The feature directory is listed rather than named feature by feature so a module added to
 * it is audited the day it appears, instead of the day somebody remembers this list exists.
 */
const API_SOURCES = [
  ...readdirSync('src/features', { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => `src/features/${entry.name}/api.ts`)
    .filter((file) => existsSync(file))
    .sort(),
  'src/utils/csrf.ts',
  'src/utils/http.ts',
]
const CONFIG_SOURCE = 'vite.config.js'

/**
 * The request helpers whose first argument is an API path, and the constant `csrf.ts` keeps
 * its own path in.
 *
 * Matching the call rather than every string in these files is deliberate: the comments
 * around them (and `NO_RETRY_PATHS` in `http.ts`) mention the same paths in prose, and a
 * document full of path-shaped sentences is not what this audit is about. The template
 * literals stop at `$` so a `${...}` substitution is not read as part of the path.
 */
const PATH_CALL = /\b(?:apiFetch|apiGet|rawFetch)(?:<[^>(]*>)?\s*\(\s*[`'"](\/[^`'"$]*)/g
const TOKEN_URL = /TOKEN_URL\s*=\s*[`'"](\/[^`'"$]*)/g

/** The first segment of a path: `/admin/users/1` and `/admin?page=2` are both `/admin`. */
const prefixOf = (path) => {
  const match = path.match(/^\/([A-Za-z][A-Za-z0-9_-]*)/)
  return match ? `/${match[1]}` : null
}

/** Where a prefix was found, so a FAIL can name the file rather than only the prefix. */
const used = {}

for (const file of API_SOURCES) {
  const source = readFileSync(file, 'utf8')

  for (const pattern of [PATH_CALL, TOKEN_URL]) {
    for (const [, path] of source.matchAll(pattern)) {
      const prefix = prefixOf(path)
      if (prefix === null) continue

      const where = used[prefix] ?? []
      if (!where.includes(file)) where.push(file)
      used[prefix] = where
    }
  }
}

// Guarding the guard, the same way `probe:i18n` does: the sources are read relative to the
// working directory, so a run from the wrong one would audit an empty set and pass. Zero
// prefixes is never a real answer - the application asks for dozens of paths.
if (Object.keys(used).length === 0) {
  console.log(`FAIL  no API paths found under ${process.cwd()}`)
  console.log('      run this through `npm run probe:paths`, from the package root')
  process.exit(1)
}

const configSource = readFileSync(CONFIG_SOURCE, 'utf8')
const arrayMatch = configSource.match(/backendPaths\s*=\s*\[([^\]]*)\]/)

if (arrayMatch === null) {
  console.log(`FAIL  backendPaths not found in ${CONFIG_SOURCE}`)
  console.log('      the proxy is built from it; every request would reach the SPA fallback')
  process.exit(1)
}

const proxied = [...arrayMatch[1].matchAll(/[`'"]([^`'"]+)[`'"]/g)].map(([, path]) => path)

// The P4 portal frontend plumbing invariants: /portal is in backendPaths and plain pass-through
// (already allowlisted above); /c is a dedicated proxy entry outside backendPaths with no
// Accept bypass and is never in backendPaths or the public-prefix allowlist.
const portalPlumbingFailures = []
const backendPaths = backendPathsFromConfig(configSource) ?? []

if (!backendPaths.includes('/portal')) {
  portalPlumbingFailures.push("FAIL  /portal is missing from backendPaths in vite.config.js")
}
if (backendPaths.includes('/c')) {
  portalPlumbingFailures.push('FAIL  /c must not be in backendPaths in vite.config.js')
}
if (!PLAIN_PASS_THROUGH_PATHS.includes('/portal') || PLAIN_PASS_THROUGH_PATHS.includes('/c')) {
  portalPlumbingFailures.push(
    'FAIL  PLAIN_PASS_THROUGH_PATHS must include /portal and exclude /c',
  )
}
if (!hasDedicatedCPortalProxy(configSource)) {
  portalPlumbingFailures.push(
    'FAIL  vite.config.js must declare a dedicated /c proxy entry with target and no bypass',
  )
}
if (PUBLIC_PREFIX_ALLOWLIST.includes('/c')) {
  portalPlumbingFailures.push('FAIL  /c must not be in PUBLIC_PREFIX_ALLOWLIST')
}

for (const line of portalPlumbingFailures) console.log(line)

const result = evaluateApiPaths({
  used,
  proxied,
  allowlist: PUBLIC_PREFIX_ALLOWLIST,
})

for (const line of result.lines) console.log(line)

const totalFailures = result.failures + portalPlumbingFailures.length

console.log(
  totalFailures === 0
    ? `\nall ${result.usedCount} API prefix(es) agree with the proxy`
    : `\n${totalFailures} prefix disagreement(s)`,
)
process.exit(totalFailures === 0 ? 0 : 1)
