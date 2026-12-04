/**
 * One entry of the reseller's own credit log, as `GET /reseller/credit-logs` answers with it.
 *
 * The row is deliberately **narrower than the admin `CreditLog`**: the reseller sees their own
 * history and no other account's, so the answer carries no `resellerId`, no `resellerUsername`
 * and no issuer - there is no second account to attribute the change to. What remains is the
 * signed delta, the stored sentence and the moment it was written.
 *
 * `amount` is a **number**, not a string: it is a JSON integer on the wire and a signed delta
 * in meaning (positive issued, negative spent), and the credits cell colours it by sign.
 *
 * `description` is the auditable sentence the write path stored, in English on purpose; the
 * search box matches it and the screen does not re-word it.
 */
export interface ResellerCreditLog {
  /** Identifier of the ledger entry, as text. */
  id: string
  /** Signed change to the balance: positive issued, negative spent. */
  amount: number
  /** English sentence describing the change, as the audit trail stores it. */
  description: string
  /** When the entry was written, as an ISO timestamp. */
  createdAt: string
}
