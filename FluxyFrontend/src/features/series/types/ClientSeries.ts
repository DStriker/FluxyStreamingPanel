/**
 * One active series as the client list and detail draw it, from `GET /client/series` and
 * `GET /client/series/{id}`.
 *
 * State, category id, counts, release date, rating, metadata, transcoding references, bouquet
 * membership and every source-adjacent field are deliberately absent.
 */
export interface ClientSeries {
  /** Identifier of the series, as text. */
  id: string
  /** Display name. */
  name: string
  /** Address of the portrait cover, or null. */
  posterUrl: string | null
  /** Display name of the category. */
  categoryName: string
}
