/**
 * The mirrored catalog of the fourteen playlist formats the backend serves.
 *
 * The list is one-for-one with `PlaylistFormatCatalog` in the backend: same canonical slugs,
 * same catalog order, same capability family. The backend is still the authority - the modal
 * offers only the family/stream combinations the row's effective capability allows, and a
 * request the server refuses is still a neutral 404 - but this mirror is what keeps the
 * options truthful before the click and what the UI unit tests pin against drift.
 */

/** The capability family a format belongs to, mirroring `PlaylistFormatFamily`. */
export type PlaylistTypeFamily = 'm3u' | 'enigma2'

/** The fourteen canonical lower-case wire slugs, in backend catalog order. */
export type PlaylistTypeSlug =
  | 'm3u'
  | 'm3u_short'
  | 'enigma2_oe16'
  | 'dreambox_oe20'
  | 'gigablue'
  | 'octagon'
  | 'starlive_v3'
  | 'starlive_v4'
  | 'starlive_v5'
  | 'webtv_list'
  | 'spark'
  | 'gst'
  | 'ipset_cfg'
  | 'zorro'

/** One catalog row: its slug, capability family and the literal locale key of its label. */
export interface PlaylistTypeDescriptor {
  slug: PlaylistTypeSlug
  family: PlaylistTypeFamily
  labelKey: string
}

/**
 * The fourteen formats in backend order, with the family each one is gated by and the locale
 * key its display label lives under. `m3u` and `m3u_short` are the M3U family, the four
 * Enigma2/OE device templates are the Enigma2 family, and the remaining text/JSON/XML/CFG
 * device templates are M3U-family.
 */
export const PLAYLIST_TYPES: readonly PlaylistTypeDescriptor[] = [
  { slug: 'm3u', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.m3u' },
  { slug: 'm3u_short', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.m3u_short' },
  {
    slug: 'enigma2_oe16',
    family: 'enigma2',
    labelKey: 'subscriptions.playlistDownload.types.enigma2_oe16',
  },
  {
    slug: 'dreambox_oe20',
    family: 'enigma2',
    labelKey: 'subscriptions.playlistDownload.types.dreambox_oe20',
  },
  { slug: 'gigablue', family: 'enigma2', labelKey: 'subscriptions.playlistDownload.types.gigablue' },
  { slug: 'octagon', family: 'enigma2', labelKey: 'subscriptions.playlistDownload.types.octagon' },
  {
    slug: 'starlive_v3',
    family: 'm3u',
    labelKey: 'subscriptions.playlistDownload.types.starlive_v3',
  },
  {
    slug: 'starlive_v4',
    family: 'm3u',
    labelKey: 'subscriptions.playlistDownload.types.starlive_v4',
  },
  {
    slug: 'starlive_v5',
    family: 'm3u',
    labelKey: 'subscriptions.playlistDownload.types.starlive_v5',
  },
  {
    slug: 'webtv_list',
    family: 'm3u',
    labelKey: 'subscriptions.playlistDownload.types.webtv_list',
  },
  { slug: 'spark', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.spark' },
  { slug: 'gst', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.gst' },
  { slug: 'ipset_cfg', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.ipset_cfg' },
  { slug: 'zorro', family: 'm3u', labelKey: 'subscriptions.playlistDownload.types.zorro' },
]

/** The catalog entries whose capability family is available, in catalog order. */
export const playlistTypesForFamilies = (
  families: readonly PlaylistTypeFamily[],
): PlaylistTypeDescriptor[] => PLAYLIST_TYPES.filter((type) => families.includes(type.family))
