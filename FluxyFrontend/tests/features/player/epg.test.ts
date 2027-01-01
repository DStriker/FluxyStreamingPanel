import { describe, expect, it } from 'vitest'
import {
  archivedProgrammes,
  currentProgramme,
  formatProgrammeRange,
  formatProgrammeTime,
  isArchiveEligible,
  isPastProgramme,
  orderProgrammes,
  resolveTimeZone,
} from '../../../src/features/player/epg'
import type { PlayerApiProgramme } from '../../../src/features/player/types'

const programme = (
  id: string,
  start: string,
  end: string,
  channelHasArchive = true,
): PlayerApiProgramme => ({
  id,
  channel_id: 'key',
  epg_channel_id: 'epg-x',
  title: `Title ${id}`,
  lang: null,
  start_date: start,
  end_date: end,
  description: null,
  channel_has_archive: channelHasArchive,
})

describe('epg helpers', () => {
  const first = programme('a', '2026-12-30T10:00:00Z', '2026-12-30T11:00:00Z')
  const second = programme('b', '2026-12-30T11:00:00Z', '2026-12-30T12:00:00Z')
  const third = programme('c', '2026-12-30T12:00:00Z', '2026-12-30T13:00:00Z')

  it('selects the programme covering now with start <= now < end boundaries', () => {
    expect(currentProgramme([first, second, third], Date.parse('2026-12-30T09:59:59Z'))).toBeNull()
    expect(currentProgramme([first, second, third], Date.parse('2026-12-30T10:00:00Z'))).toBe(
      first,
    )
    expect(currentProgramme([first, second, third], Date.parse('2026-12-30T10:59:59.999Z'))).toBe(
      first,
    )
    // At the boundary the next programme is current, not the previous one.
    expect(currentProgramme([first, second, third], Date.parse('2026-12-30T11:00:00Z'))).toBe(
      second,
    )
    expect(currentProgramme([first, second, third], Date.parse('2026-12-30T13:00:00Z'))).toBeNull()
  })

  it('marks ended programmes as past and archive-eligible only when archive is available', () => {
    const now = Date.parse('2026-12-30T12:00:00Z')
    expect(isPastProgramme(second, now)).toBe(true)
    expect(isPastProgramme(third, now)).toBe(false)
    expect(isArchiveEligible(second, now, true)).toBe(true)
    expect(isArchiveEligible(second, now, false)).toBe(false)
    expect(isArchiveEligible(third, now, true)).toBe(false)
    expect(isArchiveEligible(programme('d', '2026-12-30T10:00:00Z', '2026-12-30T11:00:00Z', false), now, true)).toBe(false)
    // A programme ended less than one archive minute ago has no valid 1-minute window yet.
    expect(
      isArchiveEligible(
        programme('e', '2026-12-30T10:00:00Z', '2026-12-30T10:00:30Z'),
        Date.parse('2026-12-30T10:00:40Z'),
        true,
      ),
    ).toBe(false)
    expect(
      isArchiveEligible(
        programme('f', '2026-12-30T10:00:00Z', '2026-12-30T10:15:30Z'),
        Date.parse('2026-12-30T10:15:31Z'),
        true,
      ),
    ).toBe(true)
  })

  it('orders programmes by start instant and returns the archived ones sorted', () => {
    const unordered = [third, first, second]
    expect(orderProgrammes(unordered).map((row) => row.id)).toEqual(['a', 'b', 'c'])
    const now = Date.parse('2026-12-30T11:30:00Z')
    expect(archivedProgrammes(unordered, now, true).map((row) => row.id)).toEqual(['a'])
    expect(archivedProgrammes(unordered, now, true)[0]).toBe(first)
    expect(archivedProgrammes(unordered, now, false)).toEqual([])
  })

  it('formats programme times in the server IANA timezone and falls back safely when invalid', () => {
    expect(formatProgrammeTime('2026-12-30T23:30:00Z', 'Europe/Berlin', 'en-GB')).toBe('00:30')
    expect(formatProgrammeRange('2026-12-30T23:30:00Z', '2026-12-31T00:15:00Z', 'Europe/Berlin', 'en-GB')).toBe(
      '00:30–01:15',
    )
    expect(resolveTimeZone('Europe/Berlin')).toBe('Europe/Berlin')
    expect(resolveTimeZone('Not/AZone')).toBeUndefined()
    expect(resolveTimeZone(null)).toBeUndefined()
    const fallback = formatProgrammeTime('2026-12-30T23:30:00Z', 'Not/AZone', 'en-GB')
    const local = new Intl.DateTimeFormat('en-GB', {
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23',
    }).format(new Date('2026-12-30T23:30:00Z'))
    expect(fallback).toBe(local)
  })
})
