import type PlayerStreamType from './PlayerStreamType'

/**
 * One visible running video stream in a Player API list.
 */
export default interface PlayerApiVideoStream {
  id: string
  name: string
  logo: string | null
  epg_channel_id: string | null
  category_id: string
  has_archive: boolean
  archive_days: number
  created_at: string
  stream_type: PlayerStreamType
  hls_capable: boolean
}
