import type { ClientAudioStream } from './ClientAudioStream'

/**
 * One page of the active audio streams catalogue, from `GET /client/audio-streams`.
 */
export interface ClientAudioStreamList {
  /** The streams this page holds, in the requested order. */
  items: ClientAudioStream[]
  /** How many streams the same filter admits, all pages together. */
  total: number
  /** One-based page this answer is. */
  page: number
  /** How many streams one page holds. */
  pageSize: number
}
