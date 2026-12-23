import type { ResellerVideoStream } from './ResellerVideoStream'

/** One page of the reseller video streams table: `GET /reseller/video-streams`. */
export interface ResellerVideoStreamList {
  /** Streams on this page, in the order asked for. */
  items: ResellerVideoStream[]
  /** How many streams match, in total. */
  total: number
  /** The page these streams are, one based. */
  page: number
  /** How many streams one page holds. */
  pageSize: number
}
