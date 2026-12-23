import { areaForRole } from '../../../utils/session'

/**
 * The five reseller content pages and the address rules for old `?tab=` and `/content/` links.
 *
 * The five areas are separate menu items and routes directly under the reseller area
 * (`/reseller/video-streams`, `/reseller/audio-streams`, `/reseller/video-on-demand`,
 * `/reseller/series`, `/reseller/bouquets`). `/reseller/content` only redirects: an old deep
 * link that still names a former tab opens the matching page, and an absent or unrecognised
 * value falls back to video streams. Every other query parameter is carried over, so a shared
 * table view keeps its page, filters and sort. Old `/reseller/content/<page>` addresses
 * redirect to the same page without the `/content` section prefix.
 */

/** The five content page keys, in rail order. */
export const CONTENT_ROUTE_KEYS = [
  'video-streams',
  'audio-streams',
  'video-on-demand',
  'series',
  'bouquets',
] as const

export type ContentRouteKey = (typeof CONTENT_ROUTE_KEYS)[number]

/** The page an old link without a usable tab opens. */
export const DEFAULT_CONTENT_ROUTE_KEY: ContentRouteKey = 'video-streams'

/** The former tab an address names, or the default when it is absent or unrecognised. */
export const contentRouteKeyFromParams = (params: URLSearchParams): ContentRouteKey => {
  const raw = params.get('tab')

  if (raw && (CONTENT_ROUTE_KEYS as readonly string[]).includes(raw)) {
    return raw as ContentRouteKey
  }

  return DEFAULT_CONTENT_ROUTE_KEY
}

/**
 * The reseller content redirect target for an old address.
 *
 * The prefix comes from `areaForRole('Reseller')`, the same rule the menu and router
 * addresses use, so a remapped reseller area moves these redirects with them. `area` lets a
 * caller (or a test) name a different prefix.
 *
 * `tab` selects the page directly under the area and is dropped; the remaining parameters
 * travel unchanged so a legacy link that also carried a table view lands on that view.
 */
export const contentRedirectTarget = (
  params: URLSearchParams,
  area: string = areaForRole('Reseller'),
): string => {
  const key = contentRouteKeyFromParams(params)
  const rest = new URLSearchParams(params)
  rest.delete('tab')
  const query = rest.toString()

  return `${area}/${key}${query ? `?${query}` : ''}`
}

/**
 * Where an old `/reseller/content/<page>` address redirects: the same address without the
 * `/content` section prefix, with its query string carried over.
 *
 * The area prefix is taken from the pathname itself (`/reseller/content/series/1/episodes`
 * becomes `/reseller/series/1/episodes`), so a remapped reseller area moves these redirects
 * with it exactly as `contentRedirectTarget` does.
 */
export const legacyContentPathTarget = (pathname: string, search = ''): string => {
  const marker = '/content'
  const index = pathname.indexOf(`${marker}/`)

  if (index === -1) return `${pathname}${search}`

  return `${pathname.slice(0, index)}/${pathname.slice(index + marker.length + 1)}${search}`
}
