/**
 * One entry of the reseller owner filter: the account and the name it is drawn by.
 *
 * The request answers the distinct owners of the caller's own subscriptions only, so the filter
 * cannot widen past `reseller_id = subject`. Mirrors `ResellerSubscriptionOwnerResponse`.
 */
export interface ResellerSubscriptionOwner {
  /** Identifier of the owner, as text. */
  id: string
  /** Login name of the owner. */
  username: string
}
