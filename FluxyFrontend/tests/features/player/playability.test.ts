import { describe, expect, it } from 'vitest'
import {
  archiveAvailability,
  isLivePlayable,
  liveUnavailableReasonKey,
} from '../../../src/features/player/playability'
import type { PlayerStreamType } from '../../../src/features/player/types'

const stream = (stream_type: PlayerStreamType, hls_capable: boolean) => ({
  stream_type,
  hls_capable,
})

describe('playability', () => {
  it('treats the backend hls_capable flag as the only live playability source', () => {
    expect(isLivePlayable({ hls_capable: true })).toBe(true)
    expect(isLivePlayable({ hls_capable: false })).toBe(false)
    for (const type of [
      'permanent',
      'ondemand',
      'redirect',
      'onlineseries',
      'vodplaylist',
      'fileplaylist',
    ] as const) {
      expect(isLivePlayable(stream(type, true))).toBe(true)
      expect(isLivePlayable(stream(type, false))).toBe(false)
    }
  })

  it('maps unavailable stream kinds to type-based reasons and generated kinds without HLS to noHls', () => {
    expect(liveUnavailableReasonKey(stream('ondemand', false))).toBe('player.unavailable.ondemand')
    expect(liveUnavailableReasonKey(stream('redirect', false))).toBe('player.unavailable.redirect')
    for (const type of ['permanent', 'onlineseries', 'vodplaylist', 'fileplaylist'] as const) {
      expect(liveUnavailableReasonKey(stream(type, false))).toBe('player.unavailable.noHls')
    }
    expect(liveUnavailableReasonKey(stream('permanent', true))).toBeNull()
    expect(liveUnavailableReasonKey(stream('redirect', true))).toBeNull()
  })

  it('falls back to the generic reason for an unknown stream type', () => {
    const unknown = { stream_type: 'unknown' as PlayerStreamType, hls_capable: false }
    expect(liveUnavailableReasonKey(unknown)).toBe('player.unavailable.generic')
  })

  it('offers archive only when recordings, the TS format and browser support all allow it', () => {
    const archived = { has_archive: true, archive_days: 7 }
    const formats = ['ts', 'hls']
    expect(archiveAvailability(archived, formats, true)).toEqual({
      available: true,
      reasonKey: null,
    })
    expect(archiveAvailability(archived, formats, false)).toEqual({
      available: false,
      reasonKey: 'player.archive.browser',
    })
    expect(archiveAvailability(archived, formats, null)).toEqual({
      available: false,
      reasonKey: 'player.archive.checking',
    })
    expect(archiveAvailability(archived, ['hls'], true)).toEqual({
      available: false,
      reasonKey: 'player.archive.noTs',
    })
    expect(archiveAvailability({ has_archive: false, archive_days: 0 }, formats, true)).toEqual({
      available: false,
      reasonKey: 'player.archive.noArchive',
    })
    expect(archiveAvailability({ has_archive: true, archive_days: 0 }, formats, true)).toEqual({
      available: false,
      reasonKey: 'player.archive.noArchive',
    })
    expect(archiveAvailability({ has_archive: false, archive_days: 7 }, formats, true)).toEqual({
      available: false,
      reasonKey: 'player.archive.noArchive',
    })
  })
})
