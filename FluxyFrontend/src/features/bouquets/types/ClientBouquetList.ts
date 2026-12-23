import type { ClientBouquet } from './ClientBouquet'

/**
 * Every bouquet the installation has, in its own order, from `GET /client/bouquets`.
 */
export interface ClientBouquetList {
  /** Every bouquet, lowest position first. */
  items: ClientBouquet[]
}
