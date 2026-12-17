import type { Role } from '../../../types'

/**
 * The answer to the reseller owner lookup: found for the caller itself or a client, and
 * identically not-found for everything else.
 *
 * Mirrors `ResellerOwnerLookupResponse`. Every miss carries the same shape — `found: false` with
 * no identifier, name or role — so an administrator, another reseller and an unknown username are
 * indistinguishable. `role` is the enum member's name as the server spells it.
 */
export interface ResellerOwnerLookup {
  /** Whether the name resolved to an account this reseller may sell to. */
  found: boolean
  /** Identifier of the account, when it was found. */
  userId: string | null
  /** Login name of the account, when it was found. */
  username: string | null
  /** Level the account holds, when it was found. */
  role: Role | null
}
