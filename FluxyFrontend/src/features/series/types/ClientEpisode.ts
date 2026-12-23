/**
 * One active episode as the client catalogue draws it, from
 * `GET /client/series/{seriesId}/episodes`.
 *
 * Source, image address, state, delivery kind, metadata and every catalogue reference are
 * deliberately absent.
 */
export interface ClientEpisode {
  /** Identifier of the episode, as text. */
  id: string
  /** Season the episode belongs to. */
  seasonNumber: number
  /** Number of the episode inside its season. */
  episodeNumber: number
  /** Display name, or null. */
  name: string | null
}
