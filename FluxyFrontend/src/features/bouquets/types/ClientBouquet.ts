/**
 * One bouquet as the client catalogue draws it, from `GET /client/bouquets`.
 *
 * Position, membership rows and every server relation are deliberately absent; only the active
 * content the bouquet holds is counted.
 */
export interface ClientBouquet {
  /** Identifier of the bouquet, as text. */
  id: string
  /** Display name. */
  name: string
  /** How many active video streams the bouquet holds. */
  videoStreamCount: number
  /** How many active audio streams the bouquet holds. */
  audioStreamCount: number
  /** How many active on-demand videos the bouquet holds. */
  videoOnDemandCount: number
  /** How many active series the bouquet holds. */
  seriesCount: number
}
