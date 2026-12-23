import { Navigate, useSearchParams } from 'react-router-dom'
import { contentRedirectTarget } from './content/contentRoutes'

/**
 * The old `/reseller/content` address, now a redirect to one of the five content pages
 * directly under the reseller area (`/reseller/video-streams`, `/reseller/series`, ...).
 *
 * There is no tab shell or tab state left here: the former `?tab=` value selects the new
 * route, and an absent or unknown value opens video streams. Old `/reseller/content/<page>`
 * addresses are redirected by `LegacyContentPage` through `legacyContentPathTarget`.
 */
export default function ContentPage() {
  const [searchParams] = useSearchParams()

  return <Navigate to={contentRedirectTarget(searchParams)} replace />
}
