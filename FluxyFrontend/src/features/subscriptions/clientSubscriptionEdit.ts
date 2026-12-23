import { isIpOrCidr } from '../../utils/ip'
import {
  isMac,
  isPlaylistId,
  WHITELIST_ENTRY_MAX_LENGTH,
  WHITELIST_MAX_ENTRIES,
} from './subscriptionRules'
import type {
  ClientIdentifierEditCapability,
  ClientIdentifierEditField,
  ClientIdentifierEditReason,
  ClientIdentifierEditing,
  ClientSubscriptionDetail,
  ClientSubscriptionUpdate,
} from './types'

/**
 * Pure helpers for the client subscription edit screen: capability/label mapping, form
 * validation keys, allowlist normalization and the update-body builder.
 *
 * The builder is an allowlist by construction: it can emit only the eight fields the server
 * accepts and only when the proposed value differs from the stored one. Any extra or forbidden
 * property a caller casts onto its input is ignored, never copied.
 */

/** The three identifier fields a client may replace when the server capability allows it. */
export const CLIENT_IDENTIFIER_FIELDS: readonly ClientIdentifierEditField[] = [
  'playlistId',
  'magMac',
  'enigma2Mac',
]

/** The capability block for one identifier field. */
export const clientIdentifierCapability = (
  editing: ClientIdentifierEditing,
  field: ClientIdentifierEditField,
): ClientIdentifierEditCapability => {
  switch (field) {
    case 'playlistId':
      return editing.playlist
    case 'magMac':
      return editing.mag
    case 'enigma2Mac':
      return editing.enigma2
  }
}

/** Whether the server capability permits editing this identifier. */
export const isClientIdentifierEditable = (capability: ClientIdentifierEditCapability): boolean =>
  capability.editable && capability.reason === 'editable'

/** Locale key for the capability reason shown beside a disabled service. */
export const clientIdentifierReasonKey = (reason: ClientIdentifierEditReason): string =>
  `clientSubscriptionEdit.reasons.${reason}`

/** Validation error key for one identifier value, or null when it passes the client shape check. */
export const clientIdentifierErrorKey = (
  field: ClientIdentifierEditField,
  raw: string,
): string | null => {
  const value = raw.trim()

  if (value.length === 0) return 'clientSubscriptionEdit.required'
  if (field === 'playlistId') {
    return isPlaylistId(value) ? null : 'clientSubscriptionEdit.playlistInvalid'
  }

  return isMac(value) ? null : 'clientSubscriptionEdit.macInvalid'
}

/** Trims allowlist entries, drops blanks and removes duplicates while preserving order. */
export const normalizeClientAllowlistEntries = (entries: readonly string[]): string[] =>
  Array.from(new Set(entries.map((entry) => entry.trim()).filter((entry) => entry.length > 0)))

/** Validation error key for one allowlist proposal, or null when it passes the client check. */
export const clientAllowlistErrorKey = (
  kind: 'ip' | 'userAgent',
  entries: readonly string[],
): string | null => {
  const normalized = normalizeClientAllowlistEntries(entries)

  if (normalized.length > WHITELIST_MAX_ENTRIES) {
    return kind === 'ip'
      ? 'clientSubscriptionEdit.ipTooMany'
      : 'clientSubscriptionEdit.userAgentTooMany'
  }

  if (kind === 'ip' && normalized.some((entry) => !isIpOrCidr(entry))) {
    return 'clientSubscriptionEdit.ipInvalid'
  }

  if (
    kind === 'userAgent' &&
    normalized.some((entry) => entry.length > WHITELIST_ENTRY_MAX_LENGTH)
  ) {
    return 'clientSubscriptionEdit.userAgentInvalid'
  }

  return null
}

type ClientSubscriptionEditableFields = Pick<
  ClientSubscriptionDetail,
  | 'playlistId'
  | 'magMac'
  | 'enigma2Mac'
  | 'ipWhitelist'
  | 'userAgentWhitelist'
  | 'preferredServerId'
  | 'isIspLock'
>

/**
 * A proposed client edit: the eight allowed fields plus arbitrary extras the builder must
 * ignore. `preferredServerId: null` is the select's clear gesture and becomes
 * `clearPreferredServer: true` in the body when the stored value was set.
 */
export type ClientSubscriptionChange = {
  playlistId?: string
  magMac?: string
  enigma2Mac?: string
  ipWhitelist?: string[]
  userAgentWhitelist?: string[]
  preferredServerId?: string | null
  clearPreferredServer?: boolean
  isIspLock?: boolean
} & Record<string, unknown>

const sameEntries = (one: readonly string[], other: readonly string[]): boolean =>
  one.length === other.length && one.every((entry, index) => entry === other[index])

/**
 * Builds the PATCH body from a proposed change. Only fields that are present in `change` and
 * differ from the stored value are included; unchanged fields are omitted and an unchanged
 * proposal returns null (no request is needed). A preferred-server set and clear are never
 * emitted together; an empty set gesture clears only when a value was stored. Forbidden or
 * unknown properties on `change` are never copied into the result.
 */
export const buildClientSubscriptionUpdate = (
  current: ClientSubscriptionEditableFields,
  change: ClientSubscriptionChange,
): ClientSubscriptionUpdate | null => {
  const next: ClientSubscriptionUpdate = {}

  if (typeof change.playlistId === 'string') {
    const value = change.playlistId.trim()

    if (value.length > 0 && value !== current.playlistId) next.playlistId = value
  }

  if (typeof change.magMac === 'string') {
    const value = change.magMac.trim()

    if (value.length > 0 && value !== current.magMac) next.magMac = value
  }

  if (typeof change.enigma2Mac === 'string') {
    const value = change.enigma2Mac.trim()

    if (value.length > 0 && value !== current.enigma2Mac) next.enigma2Mac = value
  }

  if (Array.isArray(change.ipWhitelist)) {
    const value = normalizeClientAllowlistEntries(
      change.ipWhitelist.filter((entry): entry is string => typeof entry === 'string'),
    )

    if (!sameEntries(value, current.ipWhitelist)) next.ipWhitelist = value
  }

  if (Array.isArray(change.userAgentWhitelist)) {
    const value = normalizeClientAllowlistEntries(
      change.userAgentWhitelist.filter((entry): entry is string => typeof entry === 'string'),
    )

    if (!sameEntries(value, current.userAgentWhitelist)) next.userAgentWhitelist = value
  }

  const preferredServerId =
    typeof change.preferredServerId === 'string' ? change.preferredServerId.trim() : null

  if (preferredServerId !== null && preferredServerId.length > 0) {
    if (preferredServerId !== current.preferredServerId) next.preferredServerId = preferredServerId
  } else if (
    (change.preferredServerId === null || change.clearPreferredServer === true) &&
    current.preferredServerId !== null
  ) {
    next.clearPreferredServer = true
  }

  if (typeof change.isIspLock === 'boolean' && change.isIspLock !== current.isIspLock) {
    next.isIspLock = change.isIspLock
  }

  return Object.keys(next).length > 0 ? next : null
}
