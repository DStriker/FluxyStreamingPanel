import type { ResellerAudioStream } from './ResellerAudioStream'

/** One page of the reseller audio streams table: `GET /reseller/audio-streams`. */
export interface ResellerAudioStreamList {
  /** Streams on this page, in the order asked for. */
  items: ResellerAudioStream[]
  /** How many streams match, in total. */
  total: number
  /** The page these streams are, one based. */
  page: number
  /** How many streams one page holds. */
  pageSize: number
}
