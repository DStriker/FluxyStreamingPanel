import type { BouquetMember } from './BouquetMember'

/**
 * What one bouquet holds of one content kind, as the reseller panel reads it:
 * `GET /reseller/bouquets/{id}/content?contentType=...`.
 *
 * Only the members are answered; the catalogue-wide complement is not part of this shape.
 */
export interface ResellerBouquetContent {
  /** What the bouquet holds of this kind, in the order it holds it. */
  members: BouquetMember[]
}
