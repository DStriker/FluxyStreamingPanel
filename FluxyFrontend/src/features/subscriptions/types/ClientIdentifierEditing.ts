import type { ClientIdentifierEditCapability } from './ClientIdentifierEditCapability'

/**
 * The identifier-editing capability for the three services on one client subscription.
 */
export interface ClientIdentifierEditing {
  /** Capability for the playlist identifier. */
  playlist: ClientIdentifierEditCapability
  /** Capability for the MAG MAC. */
  mag: ClientIdentifierEditCapability
  /** Capability for the Enigma2 MAC. */
  enigma2: ClientIdentifierEditCapability
}
