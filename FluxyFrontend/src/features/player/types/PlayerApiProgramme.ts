/**
 * One Player API programme row from `epg/{streamId}` (or `short_epg`).
 */
export default interface PlayerApiProgramme {
  id: string
  channel_id: string
  epg_channel_id: string | null
  title: string
  lang: string | null
  start_date: string
  end_date: string
  description: string | null
  channel_has_archive: boolean
}
