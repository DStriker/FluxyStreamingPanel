import type { EpgReloadFailure } from './types'

/**
 * The failed-source entries a reload result carries, tolerating an older server.
 *
 * The current server always includes `failedSources`, but a stale deployment may omit it or
 * answer a non-array value. Only well-formed entries with string `id`, `name` and `code` are
 * kept, mapped to exactly those three fields and in the server's order; anything else yields
 * an empty list so the page shows the warning toast alone and never opens an empty modal.
 */
export const reloadFailedSources = (result: {
  failedSources?: unknown
}): EpgReloadFailure[] => {
  if (!Array.isArray(result.failedSources)) return []

  return result.failedSources.flatMap((entry) => {
    if (entry === null || typeof entry !== 'object') return []

    const { id, name, code } = entry as { id?: unknown; name?: unknown; code?: unknown }

    if (typeof id !== 'string' || typeof name !== 'string' || typeof code !== 'string') {
      return []
    }

    return [{ id, name, code }]
  })
}
