import { describe, expect, it } from 'vitest'
import { reloadFailedSources } from '../../../src/features/epg/reloadFailures'

/**
 * The reload result helper: well-formed failure entries survive in order with only safe fields,
 * while a stale server without `failedSources` (or malformed entries) falls back to an empty
 * list so the page opens no empty modal.
 */
describe('reloadFailedSources', () => {
  it('keeps well-formed failures in order and maps exactly id, name and code', () => {
    const failures = reloadFailedSources({
      failedSources: [
        {
          id: 'a',
          name: 'Alpha',
          code: 'epg_refresh_blocked_target',
          url: 'https://secret.test/guide.xml',
          rawData: 'RAW_GUIDE_MARKER',
        },
        { id: 'b', name: 'Beta', code: 'epg_refresh_invalid_xml' },
      ],
    })

    expect(failures).toEqual([
      { id: 'a', name: 'Alpha', code: 'epg_refresh_blocked_target' },
      { id: 'b', name: 'Beta', code: 'epg_refresh_invalid_xml' },
    ])
  })

  it('drops every extra field from a valid entry', () => {
    const failures = reloadFailedSources({
      failedSources: [
        {
          id: 'a',
          name: 'Alpha',
          code: 'epg_refresh_http_failure',
          url: 'https://secret.test/guide.xml',
          rawData: 'RAW_GUIDE_MARKER',
          exception: 'System.Exception',
          ip: '10.0.0.1',
        },
      ],
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toEqual({ id: 'a', name: 'Alpha', code: 'epg_refresh_http_failure' })
    expect(Object.keys(failures[0] ?? {})).toEqual(['id', 'name', 'code'])
  })

  it('returns an empty list when failedSources is absent or not an array (stale server)', () => {
    expect(reloadFailedSources({})).toEqual([])
    expect(reloadFailedSources({ failedSources: undefined })).toEqual([])
    expect(reloadFailedSources({ failedSources: null })).toEqual([])
    expect(reloadFailedSources({ failedSources: 'nope' })).toEqual([])
    expect(reloadFailedSources({ failedSources: { id: 'a', name: 'A', code: 'c' } })).toEqual([])
    expect(reloadFailedSources({ failedSources: [] })).toEqual([])
  })

  it('drops malformed entries but keeps the valid ones in order', () => {
    const failures = reloadFailedSources({
      failedSources: [
        null,
        'not-an-object',
        { id: 'a', name: 'Alpha' },
        { id: 1, name: 'Numeric id', code: 'epg_refresh_timeout' },
        { id: 'b', name: 'Beta', code: 'epg_refresh_timeout' },
        { id: 'c', name: 'Gamma', code: null },
      ],
    })

    expect(failures).toEqual([{ id: 'b', name: 'Beta', code: 'epg_refresh_timeout' }])
  })
})
