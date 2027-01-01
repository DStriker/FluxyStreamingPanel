/**
 * One selected archive window ready for the Blob HLS VOD manifest.
 */
export default interface PlayerArchiveSelection {
  /** Monotonic key that forces a rebuild when the same window is chosen again. */
  nonce: number
  /** Stream the selected window belongs to; a different selected stream clears/hides it. */
  streamId: string
  startIso: string
  durationMinutes: number
  segmentUrl: string
  /** Programme title when the window came from an EPG row, otherwise null. */
  label: string | null
}
