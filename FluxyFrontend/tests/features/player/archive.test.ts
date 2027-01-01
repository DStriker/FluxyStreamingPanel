import { describe, expect, it } from 'vitest'
import {
  acquireArchiveBlob,
  activeArchiveSelection,
  ARCHIVE_WINDOW_DURATIONS,
  buildArchiveManifest,
  buildTimeshiftSegmentUrl,
  clampArchiveDuration,
  MAX_ARCHIVE_WINDOW_MINUTES,
  programmeWindowDuration,
  validateArchiveWindow,
} from '../../../src/features/player/archive'

const ORIGIN = 'https://panel.example'
const PLAYLIST = '0123456789abcdef0123456789abcdef'
const STREAM = '11111111-2222-3333-4444-555555555555'

describe('archive windows', () => {
  it('caps windows at 60 minutes and offers 15/30/60', () => {
    expect(MAX_ARCHIVE_WINDOW_MINUTES).toBe(60)
    expect(ARCHIVE_WINDOW_DURATIONS).toEqual([15, 30, 60])
    expect(clampArchiveDuration(0)).toBe(1)
    expect(clampArchiveDuration(61)).toBe(60)
    expect(clampArchiveDuration(12.4)).toBe(12)
    expect(clampArchiveDuration(Number.NaN)).toBe(1)
  })

  it('derives a programme window from its length, clamping to 1..60 minutes', () => {
    const endOf30m = Date.parse('2026-12-30T10:30:00Z')
    expect(
      programmeWindowDuration(
        {
          start_date: '2026-12-30T10:00:00Z',
          end_date: '2026-12-30T10:30:00Z',
        },
        endOf30m,
      ),
    ).toBe(30)
    expect(
      programmeWindowDuration(
        {
          start_date: '2026-12-30T10:00:00Z',
          end_date: '2026-12-30T12:00:00Z',
        },
        Date.parse('2026-12-30T12:00:00Z'),
      ),
    ).toBe(60)
    expect(
      programmeWindowDuration(
        {
          start_date: '2026-12-30T10:00:00Z',
          end_date: '2026-12-30T10:00:30Z',
        },
        Date.parse('2026-12-30T10:00:31Z'),
      ),
    ).toBe(1)
  })

  it('caps a just-ended fractional-minute programme to elapsed whole minutes so the window ends in the past', () => {
    const programme = {
      start_date: '2026-12-30T10:00:00Z',
      end_date: '2026-12-30T10:15:30Z',
    }
    const now = Date.parse('2026-12-30T10:15:31Z')
    const duration = programmeWindowDuration(programme, now)

    expect(duration).toBe(15)
    expect(validateArchiveWindow(programme.start_date, duration, now)).toEqual({
      valid: true,
      problem: null,
    })
    // The rounded-up 16-minute window would end after now; it must not be offered.
    expect(validateArchiveWindow(programme.start_date, 16, now).valid).toBe(false)
  })

  it('binds an archive selection to its stream and hides it when blocked or streamless', () => {
    const selection = {
      nonce: 1,
      streamId: STREAM,
      startIso: '2026-12-30T11:00:00.000Z',
      durationMinutes: 15,
      segmentUrl: `${ORIGIN}/timeshift/${PLAYLIST}/${STREAM}/15/x`,
      label: null,
    }

    expect(activeArchiveSelection(selection, STREAM, false)).toBe(selection)
    expect(activeArchiveSelection(selection, 'another-stream', false)).toBeNull()
    expect(activeArchiveSelection(selection, STREAM, true)).toBeNull()
    expect(activeArchiveSelection(selection, null, false)).toBeNull()
    expect(activeArchiveSelection(null, STREAM, false)).toBeNull()
  })

  it('requires start and end in the past and a whole duration in 1..60', () => {
    const now = Date.parse('2026-12-30T12:00:00Z')
    expect(validateArchiveWindow('2026-12-30T11:00:00Z', 60, now)).toEqual({
      valid: true,
      problem: null,
    })
    expect(validateArchiveWindow('2026-12-30T11:00:00Z', 61, now)).toEqual({
      valid: false,
      problem: 'duration',
    })
    expect(validateArchiveWindow('2026-12-30T11:00:00Z', 0, now)).toEqual({
      valid: false,
      problem: 'duration',
    })
    expect(validateArchiveWindow('2026-12-30T11:00:00Z', 15.5, now)).toEqual({
      valid: false,
      problem: 'duration',
    })
    // Start exactly now is future, and an end equal to now is allowed.
    expect(validateArchiveWindow('2026-12-30T12:00:00Z', 15, now)).toEqual({
      valid: false,
      problem: 'startFuture',
    })
    expect(validateArchiveWindow('2026-12-30T11:45:00Z', 15, now)).toEqual({
      valid: true,
      problem: null,
    })
    expect(validateArchiveWindow('2026-12-30T11:45:00.001Z', 15, now)).toEqual({
      valid: false,
      problem: 'endFuture',
    })
    expect(validateArchiveWindow('not-a-date', 15, now)).toEqual({
      valid: false,
      problem: 'invalidStart',
    })
  })
})

describe('timeshift URL and Blob manifest', () => {
  it('builds the absolute encoded P3c timeshift URL from an offset-aware start', () => {
    const url = buildTimeshiftSegmentUrl(
      PLAYLIST,
      STREAM,
      '2026-12-30T13:30:00+02:00',
      30,
      ORIGIN,
    )
    expect(url).toBe(
      `${ORIGIN}/timeshift/${PLAYLIST}/${STREAM}/30/${encodeURIComponent(
        '2026-12-30T11:30:00.000Z',
      )}`,
    )
    expect(url).toContain('T11%3A30%3A00.000Z')
    expect(url).not.toContain('+')
  })

  it('rejects a duration outside 1..60 or an invalid start instead of building a URL', () => {
    expect(() =>
      buildTimeshiftSegmentUrl(PLAYLIST, STREAM, '2026-12-30T11:30:00Z', 61, ORIGIN),
    ).toThrow(RangeError)
    expect(() =>
      buildTimeshiftSegmentUrl(PLAYLIST, STREAM, '2026-12-30T11:30:00Z', 0, ORIGIN),
    ).toThrow(RangeError)
    expect(() =>
      buildTimeshiftSegmentUrl(PLAYLIST, STREAM, 'not-a-date', 15, ORIGIN),
    ).toThrow(RangeError)
  })

  it('builds the exact one-segment VOD HLS manifest pointing at the absolute segment URL', () => {
    const segmentUrl = `${ORIGIN}/timeshift/${PLAYLIST}/${STREAM}/30/2026-12-30T11%3A30%3A00.000Z`
    expect(buildArchiveManifest(segmentUrl, 30)).toBe(
      [
        '#EXTM3U',
        '#EXT-X-VERSION:3',
        '#EXT-X-TARGETDURATION:1800',
        '#EXT-X-MEDIA-SEQUENCE:0',
        '#EXT-X-PLAYLIST-TYPE:VOD',
        '#EXTINF:1800.000,',
        segmentUrl,
        '#EXT-X-ENDLIST',
        '',
      ].join('\n'),
    )
    expect(() => buildArchiveManifest(segmentUrl, 61)).toThrow(RangeError)
  })

  it('releases an acquired Blob URL exactly once and can rebuild another lease', () => {
    const created: string[] = []
    const revoked: string[] = []
    let counter = 0
    const factory = {
      create: (manifest: string) => {
        created.push(manifest)
        counter += 1
        return `blob:test-${counter}`
      },
      revoke: (url: string) => revoked.push(url),
    }
    const first = acquireArchiveBlob('manifest-a', factory)
    expect(first.url).toBe('blob:test-1')
    first.release()
    first.release()
    expect(revoked).toEqual(['blob:test-1'])
    const second = acquireArchiveBlob('manifest-b', factory)
    expect(second.url).toBe('blob:test-2')
    second.release()
    expect(created).toEqual(['manifest-a', 'manifest-b'])
    expect(revoked).toEqual(['blob:test-1', 'blob:test-2'])
  })
})
