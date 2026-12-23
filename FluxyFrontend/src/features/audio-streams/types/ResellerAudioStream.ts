import type { AudioStreamStatus } from './AudioStreamStatus'
import type { AudioStreamType } from './AudioStreamType'

/**
 * One row of the reseller audio streams table: only the fields the panel draws.
 *
 * `GET /reseller/audio-streams` answers with these. The playback address and relay
 * settings are deliberately absent; audio streams carry no programme guide field at all.
 */
export interface ResellerAudioStream {
  /** Identifier of the stream, as text. The table shows it shortened. */
  id: string
  /** Display name, unique within its category and compared case sensitively. */
  name: string
  /** Whether the stream is active or disabled, as the name of the enum member. */
  status: AudioStreamStatus
  /** The kind of stream, which decides how it is played. */
  type: AudioStreamType
  /** Identifier of the category the stream is filed under, as text. */
  categoryId: string
  /** Display name of that category, which is what the column draws. */
  categoryName: string
  /** Address the icon is fetched from, or null when the stream has none. */
  logoUrl: string | null
}
