import { Navigate, useLocation } from 'react-router-dom'
import { legacyContentPathTarget } from './content/contentRoutes'

/**
 * Old `/reseller/content/<page>` addresses, now redirects to the no-prefix routes.
 *
 * A legacy bookmark to a content page, a series episodes screen or a bouquet content
 * screen keeps its host, path suffix and query string; only the `/content` section segment
 * is removed (`/reseller/content/series` opens `/reseller/series`). The mapping lives in
 * `contentRoutes.ts` beside the `/reseller/content` `?tab=` rule.
 */
export default function LegacyContentPage() {
  const { pathname, search } = useLocation()

  return <Navigate to={legacyContentPathTarget(pathname, search)} replace />
}
