import { describe, expect, it } from 'vitest'
import { actionsColumnWidth } from '../../../src/utils/tableWidths'
import {
  CLIENT_ACTIVITY_COLUMN_KEYS,
  CLIENT_ACTIVITY_COLUMN_WIDTHS,
  CLIENT_COLUMN_WIDTHS_KEYS,
  CLIENT_CONNECTION_LOG_TABLE_WIDTH,
  CLIENT_LIVE_COLUMN_KEYS,
  CLIENT_LIVE_COLUMN_WIDTHS,
  clientColumnWidthTotal,
} from '../../../src/features/connection-logs/clientLayout'

/**
 * The client connection-log layout: six columns without a user column, both modes summing to
 * 1190, and client-owned storage keys.
 */
describe('the client connection log layout', () => {
  it('draws six columns in each mode with no user column', () => {
    for (const keys of [CLIENT_LIVE_COLUMN_KEYS, CLIENT_ACTIVITY_COLUMN_KEYS]) {
      expect(keys).toHaveLength(6)
      expect(keys).not.toContain('user')
      expect(keys).toContain('subscription')
      expect(keys).toContain('stream')
      expect(keys).toContain('network')
      expect(keys).toContain('agent')
      expect(keys).toContain('startedAt')
    }
  })

  it('keeps end and actions mutually exclusive by mode', () => {
    expect(CLIENT_LIVE_COLUMN_KEYS).toContain('actions')
    expect(CLIENT_LIVE_COLUMN_KEYS).not.toContain('endedAt')
    expect(CLIENT_ACTIVITY_COLUMN_KEYS).toContain('endedAt')
    expect(CLIENT_ACTIVITY_COLUMN_KEYS).not.toContain('actions')
  })

  it('sums each mode to 1190', () => {
    expect(CLIENT_CONNECTION_LOG_TABLE_WIDTH).toBe(1190)
    expect(clientColumnWidthTotal(CLIENT_LIVE_COLUMN_KEYS, CLIENT_LIVE_COLUMN_WIDTHS)).toBe(1190)
    expect(
      clientColumnWidthTotal(CLIENT_ACTIVITY_COLUMN_KEYS, CLIENT_ACTIVITY_COLUMN_WIDTHS),
    ).toBe(1190)
  })

  it('sizes the live kill stub from its one button plus the margin', () => {
    expect(CLIENT_LIVE_COLUMN_WIDTHS.actions).toBe(actionsColumnWidth(1) + 45)
    expect(CLIENT_LIVE_COLUMN_WIDTHS.endedAt).toBe(0)
    expect(CLIENT_ACTIVITY_COLUMN_WIDTHS.actions).toBe(0)
  })

  it('keeps the two modes under distinct client storage keys', () => {
    expect(CLIENT_COLUMN_WIDTHS_KEYS.live).toBe(
      'fluxy.client.connectionLogs.live.columnWidths',
    )
    expect(CLIENT_COLUMN_WIDTHS_KEYS.activity).toBe(
      'fluxy.client.connectionLogs.activity.columnWidths',
    )
    expect(CLIENT_COLUMN_WIDTHS_KEYS.live).not.toBe(CLIENT_COLUMN_WIDTHS_KEYS.activity)
  })
})
