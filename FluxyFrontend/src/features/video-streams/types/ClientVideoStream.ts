/**
 * One active video stream as the client catalogue draws it, from `GET /client/video-streams`.
 *
 * State, kind, category id, programme guide flags, active source, sources, files, restream
 * parameters and every server or transcoding reference are deliberately absent.
 */
export interface ClientVideoStream {
  /** Identifier of the stream, as text. */
  id: string
  /** Display name. */
  name: string
  /** Address the icon is fetched from, or null. */
  logoUrl: string | null
  /** Display name of the category. */
  categoryName: string
}
