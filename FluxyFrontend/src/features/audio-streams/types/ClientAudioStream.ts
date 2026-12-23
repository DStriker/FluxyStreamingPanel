/**
 * One active audio stream as the client catalogue draws it, from `GET /client/audio-streams`.
 *
 * State, kind, category id, active source, sources, restream parameters and every server or
 * transcoding reference are deliberately absent.
 */
export interface ClientAudioStream {
  /** Identifier of the stream, as text. */
  id: string
  /** Display name. */
  name: string
  /** Address the icon is fetched from, or null. */
  logoUrl: string | null
  /** Display name of the category. */
  categoryName: string
}
