import { describe, expect, it } from 'vitest'
import {
  COLUMN_KEYS,
  COLUMN_WIDTHS_KEY,
  DEFAULT_COLUMN_WIDTHS,
  RESELLER_COLUMN_KEYS,
  RESELLER_COLUMN_WIDTHS_KEY,
  RESELLER_DEFAULT_COLUMN_WIDTHS,
  TABLE_WIDTH,
  columnWidthTotal,
  sortFieldOf,
} from '../../../src/features/user-logs/layout'

/**
 * The user log's layout, pinned as numbers and as its one key-to-field rule.
 *
 * Every fact here is invisible to `typecheck`, `lint` and the build: a width table that stops
 * summing to the administration's total is valid TypeScript, and a sorter that sends a field
 * the endpoint does not know compiles perfectly and is silently dropped.
 */
describe('the user log layout', () => {
  it('draws five columns, in the order the row reads', () => {
    expect([...COLUMN_KEYS]).toEqual([
      'username',
      'recordType',
      'description',
      'network',
      'createdAt',
    ])
  })

  it('sums the five widths to 1190, the total every table in this administration reaches', () => {
    expect(TABLE_WIDTH).toBe(1190)
    expect(columnWidthTotal(DEFAULT_COLUMN_WIDTHS)).toBe(TABLE_WIDTH)
  })

  it('gives the description the widest column and the network the second widest', () => {
    // The description is the row's own sentence and the column the search box matches.
    for (const key of ['username', 'recordType', 'network', 'createdAt'] as const) {
      expect(DEFAULT_COLUMN_WIDTHS.description).toBeGreaterThan(DEFAULT_COLUMN_WIDTHS[key])
    }

    // The network cell carries a flag, an address and a provider on two lines.
    for (const key of ['username', 'recordType', 'createdAt'] as const) {
      expect(DEFAULT_COLUMN_WIDTHS.network).toBeGreaterThan(DEFAULT_COLUMN_WIDTHS[key])
    }
  })

  it('maps the record-type header to the recordType field and every other key to createdAt', () => {
    expect(sortFieldOf('recordType')).toBe('recordType')
    expect(sortFieldOf('createdAt')).toBe('createdAt')
    expect(sortFieldOf('username')).toBe('createdAt')
    expect(sortFieldOf('description')).toBe('createdAt')
    expect(sortFieldOf('network')).toBe('createdAt')
  })

  it('remembers the arrangement under a namespaced key of its own', () => {
    expect(COLUMN_WIDTHS_KEY).toBe('fluxy.userLogs.columnWidths')
    expect(COLUMN_WIDTHS_KEY.startsWith('fluxy.userLogs.')).toBe(true)
  })
})

/**
 * The reseller's narrower table, pinned as numbers and as the invariants its own key count
 * implies. It is a second table over the same endpoint, so a width table that stopped summing
 * to 1190 - or a key that drifted back to the admin's storage - would otherwise be valid
 * TypeScript and a perfectly drawn table.
 */
describe('the reseller user log layout', () => {
  it('draws four columns, in the order the row reads', () => {
    expect([...RESELLER_COLUMN_KEYS]).toEqual([
      'recordType',
      'description',
      'network',
      'createdAt',
    ])
  })

  it('sums the four widths to 1190, the total every table in this administration reaches', () => {
    expect(TABLE_WIDTH).toBe(1190)
    const total = RESELLER_COLUMN_KEYS.reduce(
      (sum, key) => sum + RESELLER_DEFAULT_COLUMN_WIDTHS[key],
      0,
    )
    expect(total).toBe(TABLE_WIDTH)
    expect(RESELLER_DEFAULT_COLUMN_WIDTHS.recordType).toBe(170)
    expect(RESELLER_DEFAULT_COLUMN_WIDTHS.description).toBe(590)
    expect(RESELLER_DEFAULT_COLUMN_WIDTHS.network).toBe(220)
    expect(RESELLER_DEFAULT_COLUMN_WIDTHS.createdAt).toBe(210)
  })

  it('remembers the reseller arrangement under its own namespaced key', () => {
    expect(RESELLER_COLUMN_WIDTHS_KEY).toBe('fluxy.resellerUserLogs.columnWidths')
    expect(RESELLER_COLUMN_WIDTHS_KEY.startsWith('fluxy.resellerUserLogs.')).toBe(true)
  })

  it('keeps the admin constants and the one key-to-field mapping unchanged', () => {
    expect(COLUMN_KEYS.length).toBe(5)
    expect(columnWidthTotal(DEFAULT_COLUMN_WIDTHS)).toBe(TABLE_WIDTH)
    expect(sortFieldOf('recordType')).toBe('recordType')
    expect(sortFieldOf('createdAt')).toBe('createdAt')
  })
})
