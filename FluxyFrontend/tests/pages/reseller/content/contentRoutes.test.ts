import { describe, expect, it } from 'vitest'
import {
  CONTENT_ROUTE_KEYS,
  DEFAULT_CONTENT_ROUTE_KEY,
  contentRedirectTarget,
  contentRouteKeyFromParams,
  legacyContentPathTarget,
} from '../../../../src/pages/reseller/content/contentRoutes'

/**
 * The legacy `/reseller/content` and `/reseller/content/<page>` redirect rules. The five
 * content areas are separate no-prefix pages now, so the only address logic left is which
 * new page an old `?tab=` or `/content/` link names.
 */

describe('contentRouteKeyFromParams', () => {
  it('defaults an absent or unknown former tab to video streams', () => {
    expect(DEFAULT_CONTENT_ROUTE_KEY).toBe('video-streams')
    expect(contentRouteKeyFromParams(new URLSearchParams(''))).toBe('video-streams')
    expect(contentRouteKeyFromParams(new URLSearchParams('tab=unknown'))).toBe('video-streams')
    expect(contentRouteKeyFromParams(new URLSearchParams('tab='))).toBe('video-streams')
  })

  it('recognises all five former tab keys in rail order', () => {
    expect(CONTENT_ROUTE_KEYS).toEqual([
      'video-streams',
      'audio-streams',
      'video-on-demand',
      'series',
      'bouquets',
    ])
    for (const key of CONTENT_ROUTE_KEYS) {
      expect(contentRouteKeyFromParams(new URLSearchParams({ tab: key }))).toBe(key)
    }
  })
})

describe('contentRedirectTarget', () => {
  it('maps every former tab to its own page directly under the area without leaving tab behind', () => {
    for (const key of CONTENT_ROUTE_KEYS) {
      expect(contentRedirectTarget(new URLSearchParams({ tab: key }))).toBe(`/reseller/${key}`)
    }
  })

  it('falls back to video streams for absent or unknown tabs', () => {
    expect(contentRedirectTarget(new URLSearchParams(''))).toBe('/reseller/video-streams')
    expect(contentRedirectTarget(new URLSearchParams('tab=unknown'))).toBe(
      '/reseller/video-streams',
    )
  })

  it('keeps the other table parameters so a legacy shared view survives the move', () => {
    const previous = new URLSearchParams(
      'tab=series&page=3&search=news&categoryId=cat&status=Active&sortBy=name&sortOrder=desc',
    )
    const target = contentRedirectTarget(previous)

    expect(target).toBe(
      '/reseller/series?page=3&search=news&categoryId=cat&status=Active&sortBy=name&sortOrder=desc',
    )
    expect(previous.get('tab')).toBe('series')
  })

  it('drops an unknown tab and still carries the remaining parameters', () => {
    expect(contentRedirectTarget(new URLSearchParams('tab=wat&page=2'))).toBe(
      '/reseller/video-streams?page=2',
    )
  })

  it('derives the prefix from the reseller area when an area is given', () => {
    expect(contentRedirectTarget(new URLSearchParams({ tab: 'series' }), '/partner')).toBe(
      '/partner/series',
    )
    expect(contentRedirectTarget(new URLSearchParams('page=2'), '/partner')).toBe(
      '/partner/video-streams?page=2',
    )
  })
})

describe('legacyContentPathTarget', () => {
  it('strips the /content section segment from old page and child addresses', () => {
    for (const key of CONTENT_ROUTE_KEYS) {
      expect(legacyContentPathTarget(`/reseller/content/${key}`)).toBe(`/reseller/${key}`)
    }
    expect(
      legacyContentPathTarget('/reseller/content/series/11111111/episodes'),
    ).toBe('/reseller/series/11111111/episodes')
    expect(
      legacyContentPathTarget('/reseller/content/bouquets/33333333/content'),
    ).toBe('/reseller/bouquets/33333333/content')
  })

  it('keeps the query string so an old page view keeps its table parameters', () => {
    expect(
      legacyContentPathTarget('/reseller/content/series', '?page=3&sortBy=name&sortOrder=desc'),
    ).toBe('/reseller/series?page=3&sortBy=name&sortOrder=desc')
    expect(
      legacyContentPathTarget('/reseller/content/bouquets/33333333/content', '?tab=series'),
    ).toBe('/reseller/bouquets/33333333/content?tab=series')
  })

  it('derives the area prefix from the pathname', () => {
    expect(legacyContentPathTarget('/partner/content/series')).toBe('/partner/series')
    expect(legacyContentPathTarget('/partner/content/series/1/episodes', '?page=2')).toBe(
      '/partner/series/1/episodes?page=2',
    )
  })
})
