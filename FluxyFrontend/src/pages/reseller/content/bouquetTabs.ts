import { CONTENT_TYPE_TABS } from '../../../features/bouquets/api'
import type { ContentTypeParam } from '../../../features/bouquets/api'

/**
 * The bouquet content page's four tabs and the address parameter that selects one.
 *
 * The active tab lives in `?tab=` so a reload or a shared link opens the same kind. The four
 * values and their order are the bouquets feature's own `CONTENT_TYPE_TABS`, because the
 * admin content manager draws the same four tabs and the two screens must not disagree
 * about what a package holds or in what order.
 */

/** The four tab keys, in the order the page draws them. */
export const BOUQUET_CONTENT_TAB_KEYS = CONTENT_TYPE_TABS

/** The kind an address names, or the default (video streams) when absent or unrecognised. */
export const bouquetTabFromParams = (params: URLSearchParams): ContentTypeParam => {
  const raw = params.get('tab')

  if (raw && (BOUQUET_CONTENT_TAB_KEYS as readonly string[]).includes(raw)) {
    return raw as ContentTypeParam
  }

  return 'videostream'
}

/** The address after switching to one kind: only `tab`, because this table has no filters. */
export const withBouquetTab = (key: ContentTypeParam): URLSearchParams =>
  new URLSearchParams({ tab: key })
