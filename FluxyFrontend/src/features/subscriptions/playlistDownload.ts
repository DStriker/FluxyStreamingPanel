import { apiUrl } from '../../utils/url'
import type { SubscriptionOutputFormat } from './types'
import { playlistTypesForFamilies } from './playlistTypes'
import type { PlaylistTypeDescriptor, PlaylistTypeFamily, PlaylistTypeSlug } from './playlistTypes'

/**
 * Pure availability, default and URL logic for the «Скачать плейлист» button and modal.
 *
 * The button lives on the playlist service strip's action line in the admin/reseller
 * subscription lists (alongside copy/regenerate/delete) and on the client read-only playlist
 * strip next to its id — never in a separate Playlist column, never in the expiry cell, never in
 * the row actions and never on the edit form/details. The download target is built from the list
 * row's effective capability fields (and client rows already carry the same fields directly).
 *
 * The rules mirror the backend playlist endpoint exactly:
 *
 * - a plan-attached subscription uses the plan's effective `supportsPlaylist`/`supportsEnigma2`
 *   and effective `outputFormats`;
 * - a plan-less subscription offers the M3U family whenever it carries a playlist id and the
 *   Enigma2 family only when it also carries an `enigma2Mac`; its stream types come from the
 *   stored effective `outputFormats`;
 * - `supportsMag` alone enables neither family;
 * - stream types are ordered `ts` then `hls` and only the effective formats are offered.
 *
 * The modal offers only what this function says is available, and the button is disabled with
 * the matching hint when nothing can be downloaded. The target never causes a request that would
 * end in the server's neutral `404 playlist_not_found`.
 */

/** The two stream type wire slugs, in the order the picker offers them. */
export type PlaylistStreamType = 'ts' | 'hls'

/** The structural row facts the availability rules read. */
export interface PlaylistDownloadTarget {
  /** The playlist service's identifier, or null. */
  playlistId: string | null
  /** The Enigma2 device's MAC, or null. */
  enigma2Mac: string | null
  /** Whether a tariff plan is attached (plan capability path vs plan-less path). */
  hasPlan: boolean
  /** Effective playlist support (the plan flag when a plan is attached). */
  supportsPlaylist: boolean
  /** Effective Enigma2 support (the plan flag when a plan is attached). */
  supportsEnigma2: boolean
  /** Effective MAG support; never contributes a playlist option by itself. */
  supportsMag: boolean
  /** Effective output formats (`mpegTs` / `hls`). */
  outputFormats: readonly SubscriptionOutputFormat[]
}

/** The derived state the action and modal share for one row. */
export interface PlaylistDownloadAvailability {
  /** Whether the row carries a non-blank playlist id. */
  hasPlaylist: boolean
  /** Available catalog entries in backend order. */
  types: readonly PlaylistTypeDescriptor[]
  /** Available stream types, `ts` before `hls`. */
  streamTypes: readonly PlaylistStreamType[]
  /** Default playlist type: `m3u` when available, otherwise the first available type. */
  defaultType: PlaylistTypeSlug | null
  /** Default stream type: `ts` when available, otherwise the first available stream type. */
  defaultStreamType: PlaylistStreamType | null
  /** Whether the row can download at all. */
  canDownload: boolean
  /** Disabled tooltip key under `subscriptions.playlistDownload.*`, or null when enabled. */
  disabledHintKey: 'noPlaylist' | 'noCapability' | null
}

/** Maps the effective formats to `ts` then `hls`, dropping duplicates and unknown values. */
const normalizeStreamTypes = (formats: readonly SubscriptionOutputFormat[]): PlaylistStreamType[] => {
  const present = new Set<string>(formats)
  const streamTypes: PlaylistStreamType[] = []

  if (present.has('mpegTs')) streamTypes.push('ts')
  if (present.has('hls')) streamTypes.push('hls')

  return streamTypes
}

/** Derives the available playlist types, stream types, defaults and disabled hint for a row. */
export const playlistDownloadAvailability = (
  target: PlaylistDownloadTarget,
): PlaylistDownloadAvailability => {
  const hasPlaylist = target.playlistId !== null && target.playlistId.trim() !== ''
  const m3uAvailable = hasPlaylist && (target.hasPlan ? target.supportsPlaylist : true)
  const enigma2Available =
    hasPlaylist && (target.hasPlan ? target.supportsEnigma2 : target.enigma2Mac !== null)

  const families: PlaylistTypeFamily[] = []
  if (m3uAvailable) families.push('m3u')
  if (enigma2Available) families.push('enigma2')

  const types = playlistTypesForFamilies(families)
  const streamTypes = normalizeStreamTypes(target.outputFormats)
  const canDownload = hasPlaylist && (m3uAvailable || enigma2Available) && streamTypes.length > 0

  const defaultType = types.find((type) => type.slug === 'm3u')?.slug ?? types[0]?.slug ?? null
  const defaultStreamType = streamTypes.includes('ts') ? 'ts' : (streamTypes[0] ?? null)
  const disabledHintKey = !hasPlaylist ? 'noPlaylist' : !canDownload ? 'noCapability' : null

  return {
    hasPlaylist,
    types,
    streamTypes,
    defaultType,
    defaultStreamType,
    canDownload,
    disabledHintKey,
  }
}

/** The list-row facts the download target reads for an admin/reseller subscription row. */
export interface PlaylistDownloadRowFacts {
  /** The playlist service's identifier, or null. */
  playlistId: string | null
  /** The Enigma2 device's MAC, or null. */
  enigma2Mac: string | null
  /** The attached tariff plan identifier, or null. */
  tariffPlanId: string | null
  /** Effective playlist support. */
  supportsPlaylist: boolean
  /** Effective Enigma2 support. */
  supportsEnigma2: boolean
  /** Effective MAG support (never enables a family by itself). */
  supportsMag: boolean
  /** Effective output formats. */
  outputFormats: readonly SubscriptionOutputFormat[]
}

/**
 * Builds the download target from one admin/reseller subscription list row.
 *
 * The row's effective capability flags are already projected by the list endpoint; plan
 * presence decides the plan-attached path and comes from the row's plan identifier.
 */
export const playlistDownloadTargetFromRow = (
  row: PlaylistDownloadRowFacts,
): PlaylistDownloadTarget => ({
  playlistId: row.playlistId,
  enigma2Mac: row.enigma2Mac,
  hasPlan: row.tariffPlanId !== null,
  supportsPlaylist: row.supportsPlaylist,
  supportsEnigma2: row.supportsEnigma2,
  supportsMag: row.supportsMag,
  outputFormats: row.outputFormats,
})

/**
 * Translation key for the download button's label/tooltip and accessible name: the action when
 * enabled, otherwise the row-specific disabled hint (`noPlaylist` or `noCapability`).
 */
export const playlistDownloadTooltipKey = (
  availability: PlaylistDownloadAvailability,
): string =>
  availability.canDownload
    ? 'subscriptions.playlistDownload.action'
    : availability.disabledHintKey === 'noPlaylist'
      ? 'subscriptions.playlistDownload.noPlaylist'
      : 'subscriptions.playlistDownload.noCapability'

/** Builds the public playlist download URL through `apiUrl`, encoding the playlist id. */
export const playlistDownloadUrl = (
  playlistId: string,
  playlistType: PlaylistTypeSlug,
  streamType: PlaylistStreamType,
): string =>
  apiUrl(`/playlist/${encodeURIComponent(playlistId)}/${playlistType}/${streamType}`)
