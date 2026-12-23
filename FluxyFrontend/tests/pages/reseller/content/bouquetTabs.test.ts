import { describe, expect, it } from 'vitest'
import { CONTENT_TYPE_TABS } from '../../../../src/features/bouquets/api'
import {
  BOUQUET_CONTENT_TAB_KEYS,
  bouquetTabFromParams,
  withBouquetTab,
} from '../../../../src/pages/reseller/content/bouquetTabs'

/**
 * The bouquet content page's tab address rules. A static render cannot click a tab, so the
 * defaulting and the tab write are pinned here.
 */

describe('bouquetTabFromParams', () => {
  it('defaults an absent or unknown tab to video streams', () => {
    expect(bouquetTabFromParams(new URLSearchParams(''))).toBe('videostream')
    expect(bouquetTabFromParams(new URLSearchParams('tab=unknown'))).toBe('videostream')
    expect(bouquetTabFromParams(new URLSearchParams('tab='))).toBe('videostream')
  })

  it('recognises all four keys in the bouquets feature order', () => {
    expect(BOUQUET_CONTENT_TAB_KEYS).toEqual([
      'videostream',
      'audiostream',
      'videoondemand',
      'series',
    ])
    expect(BOUQUET_CONTENT_TAB_KEYS).toEqual(CONTENT_TYPE_TABS)
    for (const key of BOUQUET_CONTENT_TAB_KEYS) {
      expect(bouquetTabFromParams(new URLSearchParams({ tab: key }))).toBe(key)
    }
  })
})

describe('withBouquetTab', () => {
  it('writes only the tab key', () => {
    expect([...withBouquetTab('series').entries()]).toEqual([['tab', 'series']])
  })
})
