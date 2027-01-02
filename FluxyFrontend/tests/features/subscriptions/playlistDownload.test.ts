import { describe, expect, it } from 'vitest'
import logicSource from '../../../src/features/subscriptions/playlistDownload.ts?raw'
import modalSource from '../../../src/features/subscriptions/components/PlaylistDownloadModal.tsx?raw'
import subrowsSource from '../../../src/features/subscriptions/components/SubscriptionSubrows.tsx?raw'
import clientStripsSource from '../../../src/features/subscriptions/components/ClientServiceStrips.tsx?raw'
import {
  playlistDownloadAvailability,
  playlistDownloadTargetFromRow,
  playlistDownloadTooltipKey,
  playlistDownloadUrl,
} from '../../../src/features/subscriptions/playlistDownload'
import type {
  PlaylistDownloadTarget,
  PlaylistStreamType,
} from '../../../src/features/subscriptions/playlistDownload'
import {
  PLAYLIST_TYPES,
  playlistTypesForFamilies,
} from '../../../src/features/subscriptions/playlistTypes'
import { apiUrl } from '../../../src/utils/url'

const playlistId = '0123456789abcdef0123456789abcdef'

/** Removes block and line comments so source assertions match executable code, not prose. */
const stripComments = (source: string): string =>
  source.replace(/\/\*[\s\S]*?\*\//g, '').replace(/^\s*\/\/.*$/gm, '')

const target = (overrides: Partial<PlaylistDownloadTarget> = {}): PlaylistDownloadTarget => ({
  playlistId,
  enigma2Mac: null,
  hasPlan: false,
  supportsPlaylist: true,
  supportsEnigma2: true,
  supportsMag: true,
  outputFormats: ['mpegTs', 'hls'],
  ...overrides,
})

const m3uFamilySlugs = [
  'm3u',
  'm3u_short',
  'starlive_v3',
  'starlive_v4',
  'starlive_v5',
  'webtv_list',
  'spark',
  'gst',
  'ipset_cfg',
  'zorro',
]

const enigma2FamilySlugs = ['enigma2_oe16', 'dreambox_oe20', 'gigablue', 'octagon']

describe('playlist catalog mirror', () => {
  it('pins the fourteen canonical slugs in backend order with their families', () => {
    expect(PLAYLIST_TYPES.map((descriptor) => descriptor.slug)).toEqual([
      'm3u',
      'm3u_short',
      'enigma2_oe16',
      'dreambox_oe20',
      'gigablue',
      'octagon',
      'starlive_v3',
      'starlive_v4',
      'starlive_v5',
      'webtv_list',
      'spark',
      'gst',
      'ipset_cfg',
      'zorro',
    ])
    expect(PLAYLIST_TYPES).toHaveLength(14)
    expect(PLAYLIST_TYPES.filter((descriptor) => descriptor.family === 'm3u').map((d) => d.slug)).toEqual(
      m3uFamilySlugs,
    )
    expect(
      PLAYLIST_TYPES.filter((descriptor) => descriptor.family === 'enigma2').map((d) => d.slug),
    ).toEqual(enigma2FamilySlugs)
    expect(new Set(PLAYLIST_TYPES.map((descriptor) => descriptor.labelKey)).size).toBe(14)
  })

  it('filters the catalog by available families in catalog order', () => {
    expect(playlistTypesForFamilies(['m3u']).map((d) => d.slug)).toEqual(m3uFamilySlugs)
    expect(playlistTypesForFamilies(['enigma2']).map((d) => d.slug)).toEqual(enigma2FamilySlugs)
    expect(playlistTypesForFamilies(['m3u', 'enigma2'])).toHaveLength(14)
    expect(playlistTypesForFamilies([])).toEqual([])
  })
})

describe('playlist download availability', () => {
  it('offers both families and both stream types with m3u/ts defaults when a plan allows them', () => {
    const availability = playlistDownloadAvailability(
      target({
        hasPlan: true,
        supportsPlaylist: true,
        supportsEnigma2: true,
        outputFormats: ['mpegTs', 'hls'],
      }),
    )

    expect(availability.hasPlaylist).toBe(true)
    expect(availability.types.map((d) => d.slug)).toEqual([
      'm3u',
      'm3u_short',
      'enigma2_oe16',
      'dreambox_oe20',
      'gigablue',
      'octagon',
      'starlive_v3',
      'starlive_v4',
      'starlive_v5',
      'webtv_list',
      'spark',
      'gst',
      'ipset_cfg',
      'zorro',
    ])
    expect(availability.types).toHaveLength(14)
    expect(availability.streamTypes).toEqual(['ts', 'hls'])
    expect(availability.defaultType).toBe('m3u')
    expect(availability.defaultStreamType).toBe('ts')
    expect(availability.canDownload).toBe(true)
    expect(availability.disabledHintKey).toBeNull()
  })

  it('offers only the M3U family and only ts for an M3U TS-only plan', () => {
    const availability = playlistDownloadAvailability(
      target({
        hasPlan: true,
        supportsPlaylist: true,
        supportsEnigma2: false,
        outputFormats: ['mpegTs'],
      }),
    )

    expect(availability.types.map((d) => d.slug)).toEqual(m3uFamilySlugs)
    expect(availability.streamTypes).toEqual(['ts'])
    expect(availability.defaultType).toBe('m3u')
    expect(availability.defaultStreamType).toBe('ts')
    expect(availability.canDownload).toBe(true)
  })

  it('offers only the four Enigma2 slugs and defaults to the first one when hls is the only format', () => {
    const availability = playlistDownloadAvailability(
      target({
        hasPlan: true,
        supportsPlaylist: false,
        supportsEnigma2: true,
        outputFormats: ['hls'],
      }),
    )

    expect(availability.types.map((d) => d.slug)).toEqual(enigma2FamilySlugs)
    expect(availability.streamTypes).toEqual(['hls'])
    expect(availability.defaultType).toBe('enigma2_oe16')
    expect(availability.defaultStreamType).toBe('hls')
    expect(availability.canDownload).toBe(true)
  })

  it('disables a MAG-only plan with noCapability and offers no types', () => {
    const availability = playlistDownloadAvailability(
      target({
        hasPlan: true,
        supportsPlaylist: false,
        supportsEnigma2: false,
        supportsMag: true,
        outputFormats: ['mpegTs', 'hls'],
      }),
    )

    expect(availability.hasPlaylist).toBe(true)
    expect(availability.types).toEqual([])
    expect(availability.streamTypes).toEqual(['ts', 'hls'])
    expect(availability.defaultType).toBeNull()
    expect(availability.defaultStreamType).toBe('ts')
    expect(availability.canDownload).toBe(false)
    expect(availability.disabledHintKey).toBe('noCapability')
  })

  it('treats empty effective formats as noCapability even when a family is available', () => {
    const availability = playlistDownloadAvailability(
      target({ hasPlan: true, supportsPlaylist: true, supportsEnigma2: true, outputFormats: [] }),
    )

    expect(availability.types).toHaveLength(14)
    expect(availability.streamTypes).toEqual([])
    expect(availability.defaultStreamType).toBeNull()
    expect(availability.canDownload).toBe(false)
    expect(availability.disabledHintKey).toBe('noCapability')
  })

  it('plan-less rows use the playlist id for the M3U family and the Enigma2 MAC for Enigma2', () => {
    const m3uOnly = playlistDownloadAvailability(
      target({ hasPlan: false, enigma2Mac: null, outputFormats: ['mpegTs'] }),
    )
    expect(m3uOnly.types.map((d) => d.slug)).toEqual(m3uFamilySlugs)
    expect(m3uOnly.streamTypes).toEqual(['ts'])
    expect(m3uOnly.canDownload).toBe(true)

    const both = playlistDownloadAvailability(
      target({
        hasPlan: false,
        supportsPlaylist: false,
        supportsEnigma2: false,
        enigma2Mac: 'AA:BB:CC:DD:EE:FF',
        outputFormats: ['mpegTs', 'hls'],
      }),
    )
    expect(both.types).toHaveLength(14)
    expect(both.streamTypes).toEqual(['ts', 'hls'])
    expect(both.defaultType).toBe('m3u')
    expect(both.defaultStreamType).toBe('ts')
    expect(both.canDownload).toBe(true)
  })

  it('disables with noPlaylist when the playlist id is null or blank, even with an Enigma2 MAC', () => {
    for (const playlistIdValue of [null, '', '   ']) {
      const availability = playlistDownloadAvailability(
        target({
          playlistId: playlistIdValue,
          enigma2Mac: 'AA:BB:CC:DD:EE:FF',
          outputFormats: ['mpegTs', 'hls'],
        }),
      )

      expect(availability.hasPlaylist).toBe(false)
      expect(availability.types).toEqual([])
      expect(availability.streamTypes).toEqual(['ts', 'hls'])
      expect(availability.defaultType).toBeNull()
      expect(availability.defaultStreamType).toBe('ts')
      expect(availability.canDownload).toBe(false)
      expect(availability.disabledHintKey).toBe('noPlaylist')
    }
  })

  it('drops duplicate and unknown output formats and orders ts before hls', () => {
    const availability = playlistDownloadAvailability(
      target({
        hasPlan: true,
        supportsPlaylist: true,
        supportsEnigma2: false,
        outputFormats: ['hls', 'bogus', 'hls', 'mpegTs'] as unknown as PlaylistDownloadTarget['outputFormats'],
      }),
    )

    expect(availability.streamTypes).toEqual<PlaylistStreamType[]>(['ts', 'hls'])
    expect(availability.defaultStreamType).toBe('ts')
  })
})

describe('playlist download target from a subscription list row', () => {
  it('maps an admin/reseller row with an attached plan to hasPlan true and keeps row capability fields', () => {
    const mapped = playlistDownloadTargetFromRow({
      playlistId,
      enigma2Mac: null,
      tariffPlanId: 'plan-1',
      supportsPlaylist: false,
      supportsEnigma2: true,
      supportsMag: false,
      outputFormats: ['mpegTs'],
    })

    expect(mapped).toEqual({
      playlistId,
      enigma2Mac: null,
      hasPlan: true,
      supportsPlaylist: false,
      supportsEnigma2: true,
      supportsMag: false,
      outputFormats: ['mpegTs'],
    })
    expect(playlistDownloadAvailability(mapped).types.map((d) => d.slug)).toEqual(
      enigma2FamilySlugs,
    )
  })

  it('maps a plan-less row to hasPlan false and applies the server plan-less rules', () => {
    const mapped = playlistDownloadTargetFromRow({
      playlistId,
      enigma2Mac: 'AA:BB:CC:DD:EE:FF',
      tariffPlanId: null,
      supportsPlaylist: true,
      supportsEnigma2: true,
      supportsMag: true,
      outputFormats: ['mpegTs', 'hls'],
    })

    expect(mapped.hasPlan).toBe(false)
    expect(playlistDownloadAvailability(mapped).types).toHaveLength(14)
    expect(playlistDownloadAvailability(mapped).streamTypes).toEqual(['ts', 'hls'])
  })

  it('keeps a missing playlist id on the row target so the service strip disables with noPlaylist', () => {
    const mapped = playlistDownloadTargetFromRow({
      playlistId: null,
      enigma2Mac: 'AA:BB:CC:DD:EE:FF',
      tariffPlanId: null,
      supportsPlaylist: true,
      supportsEnigma2: true,
      supportsMag: true,
      outputFormats: ['mpegTs'],
    })

    expect(playlistDownloadAvailability(mapped).disabledHintKey).toBe('noPlaylist')
  })
})

describe('playlist download URL and no-network contract', () => {
  it('builds the public playlist path through apiUrl with the playlist id encoded', () => {
    expect(playlistDownloadUrl(playlistId, 'm3u', 'ts')).toBe(
      apiUrl(`/playlist/${playlistId}/m3u/ts`),
    )
    expect(playlistDownloadUrl('a b/c?d&e', 'enigma2_oe16', 'hls')).toBe(
      apiUrl('/playlist/a%20b%2Fc%3Fd%26e/enigma2_oe16/hls'),
    )
  })

  it('uses no apiFetch call for the download and opens the URL in a new tab with noopener/noreferrer', () => {
    const modalCode = stripComments(modalSource)

    expect(logicSource).not.toMatch(/\bapiFetch\b/)
    expect(logicSource).not.toMatch(/\bfetch\s*\(/)
    expect(modalSource).not.toMatch(/\bapiFetch\b/)
    expect(modalSource).not.toMatch(/\bfetch\s*\(/)
    expect(modalCode).toMatch(
      /window\.open\(\s*playlistDownloadUrl\(playlistId,\s*playlistType,\s*streamType\),\s*'_blank',\s*'noopener,noreferrer'\s*\)/,
    )
    expect(modalCode).not.toMatch(/from '.*utils\/http'/)
  })

  it('maps availability to the action or disabled hint translation key', () => {
    expect(playlistDownloadTooltipKey(playlistDownloadAvailability(target()))).toBe(
      'subscriptions.playlistDownload.action',
    )
    expect(
      playlistDownloadTooltipKey(
        playlistDownloadAvailability(target({ playlistId: null, hasPlan: false })),
      ),
    ).toBe('subscriptions.playlistDownload.noPlaylist')
    expect(
      playlistDownloadTooltipKey(
        playlistDownloadAvailability(
          target({ hasPlan: true, supportsPlaylist: false, supportsEnigma2: false }),
        ),
      ),
    ).toBe('subscriptions.playlistDownload.noCapability')
  })

  it('places the download button on playlist service strips with availability hints and no row-action cluster', () => {
    const subrowsCode = stripComments(subrowsSource)
    const clientCode = stripComments(clientStripsSource)

    expect(subrowsCode).toMatch(/playlistDownloadAvailability\(/)
    expect(subrowsCode).toMatch(/playlistDownloadTargetFromRow\(subscription\)/)
    expect(subrowsCode).toMatch(/key: 'download'/)
    expect(subrowsCode).toMatch(/icon: <DownloadOutlined \/>/)
    expect(subrowsCode).toMatch(/gated: false/)
    expect(subrowsCode).toMatch(/disabled: !playlistAvailability\.canDownload/)
    expect(subrowsCode.indexOf("key: 'download'")).toBeLessThan(
      subrowsCode.indexOf("key: 'regenerate'"),
    )
    expect(subrowsCode).not.toMatch(/RowActions/)
    expect(clientCode).toMatch(/playlistDownloadAvailability\(subscription\)/)
    expect(clientCode).toMatch(/playlistDownloadTooltipKey\(availability\)/)
    expect(clientCode).toMatch(/<DownloadOutlined \/>/)
    expect(clientCode).toMatch(/aria-label=\{downloadLabel\}/)
    expect(clientCode).toMatch(/hinted\(/)
    expect(clientCode).not.toMatch(/CopyOutlined|ReloadOutlined|DeleteOutlined|RowActions/)
  })
})
