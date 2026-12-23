import type { ClientVideoStream } from './ClientVideoStream'

/**
 * One page of the active video streams catalogue, from `GET /client/video-streams`.
 */
export interface ClientVideoStreamList {
  /** The streams this page holds, in the requested order. */
  items: ClientVideoStream[]
  /** How many streams the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many streams one page holds. */
  pageSize: number
}
