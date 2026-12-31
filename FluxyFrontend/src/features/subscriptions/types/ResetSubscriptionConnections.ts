/**
 * The answer to a reset-all-connections request: the stable outcome code, the server's sentence
 * and how many live connection rows were stamped ended by the reset.
 */
export interface ResetSubscriptionConnections {
  /** Stable outcome code: `connections_reset`. */
  code: string
  /** Server sentence naming the reset count. */
  message: string
  /** Number of live connection rows the reset ended. */
  resetCount: number
}
