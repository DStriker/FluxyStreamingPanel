/**
 * Type declarations for the pure dev-proxy routing module so the Vitest suite (TypeScript,
 * `allowJs: false`) can import it while `vite.config.js` imports the same module under Node.
 */

export declare const PLAIN_PASS_THROUGH_PATHS: readonly string[]

export declare const BACKEND_AUTHORITY_PATHS: readonly string[]

export interface ProxyRequest {
  headers?: {
    accept?: string
  }
  url?: string
}

export interface ProxyEntry {
  target: string
  changeOrigin?: boolean
  headers: {
    'X-Forwarded-Proto': string
  }
  bypass: (request: ProxyRequest) => string | undefined
}

export declare function isPlainPassThrough(prefix: string): boolean

export declare function usesBackendAuthority(prefix: string): boolean

export declare function targetProtocolOf(target: string): 'http' | 'https'

export declare function backendAuthorityHeaders(target: string): {
  'X-Forwarded-Proto': 'http' | 'https'
}

export declare function backendProxyEntry(prefix: string, target: string): ProxyEntry

export declare function wantsDocument(request: ProxyRequest): boolean

export declare function backendPathsFromConfig(configSource: string): string[] | null

export declare function hasDedicatedCPortalProxy(configSource: string): boolean

export declare function proxyBypass(
  prefix: string,
  request: ProxyRequest,
): string | undefined
