import { actionsColumnWidth } from '../../utils/tableWidths'

/**
 * The client connection log's two modes: no user column, the same total width, and own storage
 * keys under `fluxy.client.*`.
 *
 * The live view keeps the disabled kill stub and has no end column; the activity view draws the
 * end column and no actions column. Both draw six columns summing to the shared total 1190.
 */
export const CLIENT_CONNECTION_LOG_TABLE_WIDTH = 1190

export type ClientConnectionLogColumnKey =
  | 'subscription'
  | 'stream'
  | 'network'
  | 'agent'
  | 'startedAt'
  | 'endedAt'
  | 'actions'

export const CLIENT_LIVE_COLUMN_KEYS: readonly ClientConnectionLogColumnKey[] = [
  'subscription',
  'stream',
  'network',
  'agent',
  'startedAt',
  'actions',
]

export const CLIENT_ACTIVITY_COLUMN_KEYS: readonly ClientConnectionLogColumnKey[] = [
  'subscription',
  'stream',
  'network',
  'agent',
  'startedAt',
  'endedAt',
]

export const CLIENT_LIVE_COLUMN_WIDTHS: Record<ClientConnectionLogColumnKey, number> = {
  subscription: 150,
  stream: 349,
  network: 180,
  agent: 210,
  startedAt: 200,
  endedAt: 0,
  actions: actionsColumnWidth(1) + 45,
}

export const CLIENT_ACTIVITY_COLUMN_WIDTHS: Record<ClientConnectionLogColumnKey, number> = {
  subscription: 150,
  stream: 280,
  network: 180,
  agent: 180,
  startedAt: 200,
  endedAt: 200,
  actions: 0,
}

export const CLIENT_COLUMN_WIDTHS_KEYS = {
  live: 'fluxy.client.connectionLogs.live.columnWidths',
  activity: 'fluxy.client.connectionLogs.activity.columnWidths',
} as const

export const clientColumnWidthTotal = (
  keys: readonly ClientConnectionLogColumnKey[],
  widths: Record<ClientConnectionLogColumnKey, number>,
): number => keys.reduce((total, key) => total + widths[key], 0)
