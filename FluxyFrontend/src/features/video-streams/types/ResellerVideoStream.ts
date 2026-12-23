import type { VideoStreamStatus } from './VideoStreamStatus'
import type { VideoStreamType } from './VideoStreamType'

/**
 * One row of the reseller video streams table: only the fields the panel draws.
 *
 * `GET /reseller/video-streams` answers with these. The playback address, relay settings
 * and guide identifiers are deliberately absent; whether a guide is configured arrives
 * only as the derived `hasEpg` flag.
 */
export interface ResellerVideoStream {
  /** Identifier of the stream, as text. The table shows it shortened. */
  id: string
  /** Display name, unique within its category and compared case sensitively. */
  name: string
  /** Whether the stream is active or disabled, as the name of the enum member. */
  status: VideoStreamStatus
  /** The kind of stream, which decides what it broadcasts. */
  type: VideoStreamType
  /** Identifier of the category the stream is filed under, as text. */
  categoryId: string
  /** Display name of that category, which is what the column draws. */
  categoryName: string
  /** Address the icon is fetched from, or null when the stream has none. */
  logoUrl: string | null
  /** Whether the stream carries a programme guide at all. */
  hasEpg: boolean
}
