/**
 * Type declarations for the pure dev-proxy routing module so the Vitest suite (TypeScript,
 * `allowJs: false`) can import it while `vite.config.js` imports the same module under Node.
 */

export declare const PLAIN_PASS_THROUGH_PATHS: readonly string[]

export interface ProxyRequest {
  headers?: {
    accept?: string
  }
  url?: string
}

export declare function isPlainPassThrough(prefix: string): boolean

export declare function wantsDocument(request: ProxyRequest): boolean

export declare function backendPathsFromConfig(configSource: string): string[] | null

export declare function hasDedicatedCPortalProxy(configSource: string): boolean

export declare function proxyBypass(
  prefix: string,
  request: ProxyRequest,
): string | undefined
