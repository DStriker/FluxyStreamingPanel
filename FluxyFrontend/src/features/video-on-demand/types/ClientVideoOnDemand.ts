/**
 * One active on-demand item as the client catalogue draws it, from
 * `GET /client/video-on-demand`.
 *
 * State, kind, category id, source, subtitle, playback and image addresses, metadata, ratings
 * and every server or transcoding reference are deliberately absent.
 */
export interface ClientVideoOnDemand {
  /** Identifier of the item, as text. */
  id: string
  /** Display name. */
  name: string
  /** Address of the portrait cover, or null. */
  posterUrl: string | null
  /** Display name of the category. */
  categoryName: string
}
