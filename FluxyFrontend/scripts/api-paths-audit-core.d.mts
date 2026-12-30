/**
 * Type declarations for the pure API-path audit module so the Vitest suite (TypeScript,
 * `allowJs: false`) can import it while `probe:paths` runs the same module under Node.
 */

export declare const PUBLIC_PREFIX_ALLOWLIST: readonly string[]

export declare const PUBLIC_PREFIX_RATIONALE: Readonly<Record<string, string>>

export interface ApiPathsAuditInput {
  used: Record<string, string[]>
  proxied: Iterable<string>
  allowlist?: readonly string[]
}

export interface ApiPathsAuditResult {
  failures: number
  lines: string[]
  usedCount: number
}

export declare function evaluateApiPaths(input: ApiPathsAuditInput): ApiPathsAuditResult
