import type { PlayerApiProgramme } from './types'

/**
 * The programme whose `start_date <= now < end_date` covers the instant, or null.
 *
 * ISO `start_date`/`end_date` are compared as absolute instants; display timezone never
 * participates in the boundary decision.
 */
export const currentProgramme = (
  programmes: readonly PlayerApiProgramme[],
  nowMs: number,
): PlayerApiProgramme | null => {
  for (const programme of programmes) {
    const start = Date.parse(programme.start_date)
    const end = Date.parse(programme.end_date)

    if (Number.isFinite(start) && Number.isFinite(end) && start <= nowMs && nowMs < end) {
      return programme
    }
  }

  return null
}

/** Programmes ordered by absolute start instant, then identifier. */
export const orderProgrammes = (
  programmes: readonly PlayerApiProgramme[],
): PlayerApiProgramme[] =>
  [...programmes].sort((left, right) => {
    const leftStart = Date.parse(left.start_date)
    const rightStart = Date.parse(right.start_date)
    const startDelta = (Number.isFinite(leftStart) ? leftStart : 0) - (Number.isFinite(rightStart) ? rightStart : 0)

    if (startDelta !== 0) return startDelta
    return left.id.localeCompare(right.id)
  })

/** Whether a programme has already ended at the instant (`end_date <= now`). */
export const isPastProgramme = (
  programme: Pick<PlayerApiProgramme, 'end_date'>,
  nowMs: number,
): boolean => {
  const end = Date.parse(programme.end_date)
  return Number.isFinite(end) && end <= nowMs
}

/**
 * Whether one EPG row may be replayed from archive: archive is available for the stream,
 * the guide marks the channel as archived, the programme has ended with a non-empty span and
 * at least one whole archive minute has elapsed from its start (the archive API's minimum
 * window is one minute, so a shorter elapsed span could not be played).
 */
export const isArchiveEligible = (
  programme: Pick<PlayerApiProgramme, 'start_date' | 'end_date' | 'channel_has_archive'>,
  nowMs: number,
  archiveAvailable: boolean,
): boolean => {
  if (!archiveAvailable || !programme.channel_has_archive) return false

  const start = Date.parse(programme.start_date)
  const end = Date.parse(programme.end_date)

  return (
    Number.isFinite(start) &&
    Number.isFinite(end) &&
    start < end &&
    end <= nowMs &&
    nowMs - start >= 60_000
  )
}

/** Ended archive-eligible programmes, sorted by start instant. */
export const archivedProgrammes = (
  programmes: readonly PlayerApiProgramme[],
  nowMs: number,
  archiveAvailable: boolean,
): PlayerApiProgramme[] =>
  orderProgrammes(
    programmes.filter((programme) => isArchiveEligible(programme, nowMs, archiveAvailable)),
  )

/**
 * The IANA timezone the server reported, or undefined when absent/invalid so
 * `Intl.DateTimeFormat` falls back to the browser timezone.
 */
export const resolveTimeZone = (timeZone: string | null | undefined): string | undefined => {
  if (!timeZone) return undefined

  try {
    new Intl.DateTimeFormat('en', { timeZone }).format()
    return timeZone
  } catch {
    return undefined
  }
}

/** Formats one ISO instant as HH:mm in the server's timezone with browser fallback. */
export const formatProgrammeTime = (
  iso: string,
  timeZone: string | null | undefined,
  locale?: string,
): string => {
  const resolved = resolveTimeZone(timeZone)
  const date = new Date(iso)

  return new Intl.DateTimeFormat(locale ?? undefined, {
    ...(resolved ? { timeZone: resolved } : {}),
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(date)
}

/** Formats a programme's start–end range as local-looking HH:mm–HH:mm in server time. */
export const formatProgrammeRange = (
  startIso: string,
  endIso: string,
  timeZone: string | null | undefined,
  locale?: string,
): string =>
  `${formatProgrammeTime(startIso, timeZone, locale)}–${formatProgrammeTime(
    endIso,
    timeZone,
    locale,
  )}`
