import type { EpisodeStatus } from './EpisodeStatus'
import type { EpisodeType } from './EpisodeType'

/**
 * One row of the reseller episode table of one series:
 * `GET /reseller/series/{seriesId}/episodes`.
 *
 * Only the safe columns travel here; no playback address, image address or metadata body.
 */
export interface ResellerEpisode {
  /** Identifier of the episode, as text. */
  id: string
  /** Series the episode belongs to, as text. */
  seriesId: string
  /** Season the episode belongs to. */
  seasonNumber: number
  /** Number of the episode inside its season. */
  episodeNumber: number
  /** Display name, or null. */
  name: string | null
  /** Whether the episode is published. */
  status: EpisodeStatus
  /** How the episode is delivered. */
  type: EpisodeType
  /** Release date as `yyyy-MM-dd`, or null. */
  releaseDate: string | null
  /** Rating from 0 to 10, or null. */
  rating: number | null
}
