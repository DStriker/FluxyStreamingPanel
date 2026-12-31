import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { App, Button, Card, DatePicker, Segmented, Space, Tag, Typography } from 'antd'
import type { TableColumnsType } from 'antd'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { PauseCircleOutlined, ReloadOutlined, StopOutlined } from '@ant-design/icons'
import { CONNECTION_LOGS_PAGE_SIZE } from '../../features/connection-logs/api'
import type { ConnectionLogSortField, ConnectionLogState } from '../../features/connection-logs/api'
import type { ClientConnectionLog, ConnectionStreamKind } from '../../features/connection-logs/types'
import { durationText } from '../../features/connection-logs/duration'
import {
  STARTED_FROM_KEY,
  STARTED_TO_KEY,
  rangeFromPicker,
  rangePickerValue,
  startRangeForMode,
} from '../../features/connection-logs/startRange'
import {
  CLIENT_ACTIVITY_COLUMN_KEYS,
  CLIENT_ACTIVITY_COLUMN_WIDTHS,
  CLIENT_COLUMN_WIDTHS_KEYS,
  CLIENT_LIVE_COLUMN_KEYS,
  CLIENT_LIVE_COLUMN_WIDTHS,
} from '../../features/connection-logs/clientLayout'
import type { ClientConnectionLogColumnKey } from '../../features/connection-logs/clientLayout'
import ConnectionNetworkCell from '../../features/connection-logs/components/ConnectionNetworkCell'
import UserAgentCell from '../../components/table/UserAgentCell'
import { useClientConnectionLogs } from '../../features/connection-logs/hooks/queries'
import { useResetClientSubscriptionConnections } from '../../features/subscriptions/hooks/mutations'
import { useProfile } from '../../features/profile/hooks/queries'
import { clientSubscriptionPath } from '../../features/client-dashboard/links'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { formatDay, formatTimestamp } from '../../utils/dateFormat'
import { hinted } from '../../utils/hinted'
import { messageForError } from '../../utils/http'
import { enumParam, withFilter } from '../../utils/tableParams'
import { tableResults } from '../../utils/tableResults'

const AUTO_REFRESH_MS = 30_000
const KINDS: readonly ConnectionStreamKind[] = ['video', 'audio', 'vod', 'series', 'timeshift']

type ClientConnectionLogMode = 'live' | 'activity'

const SECTION_MODES: Record<string, ClientConnectionLogMode> = {
  'clientNav.items.clientLiveConnections': 'live',
  'clientNav.items.clientConnectionLogs': 'activity',
}

interface ClientConnectionLogModeSpec {
  state: ConnectionLogState
  showsEnd: boolean
  showsStartRange: boolean
  columns: readonly ClientConnectionLogColumnKey[]
  widths: Record<ClientConnectionLogColumnKey, number>
  storageKey: string
}

const MODE_SPECS: Record<ClientConnectionLogMode, ClientConnectionLogModeSpec> = {
  live: {
    state: 'live',
    showsEnd: false,
    showsStartRange: false,
    columns: CLIENT_LIVE_COLUMN_KEYS,
    widths: CLIENT_LIVE_COLUMN_WIDTHS,
    storageKey: CLIENT_COLUMN_WIDTHS_KEYS.live,
  },
  activity: {
    state: 'all',
    showsEnd: true,
    showsStartRange: true,
    columns: CLIENT_ACTIVITY_COLUMN_KEYS,
    widths: CLIENT_ACTIVITY_COLUMN_WIDTHS,
    storageKey: CLIENT_COLUMN_WIDTHS_KEYS.activity,
  },
}

/** The address filters this page reads: no owner, stream or server selectors. */
const FILTER_KEYS = ['country', 'ip', 'isp', 'userAgent', 'subscriptionId'] as const
type FilterKey = (typeof FILTER_KEYS)[number]

/**
 * The client's connection log - one module behind two section keys, keyed by mode.
 *
 * The live view shows open sessions with a disabled kill stub and no end column; the activity
 * view shows finished and live sessions with an end column, duration and no actions column.
 * Neither draws a user column or a clear-all, and the server scopes every row to the caller's
 * own subscriptions.
 */
export default function ConnectionLogsPage({ sectionKey }: { sectionKey: string }) {
  const mode = SECTION_MODES[sectionKey]

  if (!mode) {
    throw new Error(`ClientConnectionLogsPage: unknown section key "${sectionKey}".`)
  }

  return <ClientConnectionLogScreen key={mode} mode={mode} />
}

function ClientConnectionLogScreen({ mode }: { mode: ClientConnectionLogMode }) {
  const { t, i18n } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()
  const spec = MODE_SPECS[mode]

  const table = useServerTable<ClientConnectionLog, ConnectionLogSortField>({
    defaultSort: { by: 'startedAt', order: 'desc' },
    sortFields: ['startedAt', 'endedAt'],
    pageSize: CONNECTION_LOGS_PAGE_SIZE,
  })

  const [searchParams, setSearchParams] = useSearchParams()
  const kind = enumParam<ConnectionStreamKind>(searchParams, 'kind', KINDS) ?? 'video'
  const [autoRefresh, setAutoRefresh] = useState(true)

  const filters = Object.fromEntries(
    FILTER_KEYS.map((key) => [key, searchParams.get(key) || null]),
  ) as Record<FilterKey, string | null>

  const startedRange = startRangeForMode(searchParams, spec.showsStartRange)

  const logsQuery = useClientConnectionLogs({
    kind,
    state: spec.state,
    ...table.query,
    subscriptionId: filters.subscriptionId,
    ip: filters.ip,
    country: filters.country,
    isp: filters.isp,
    userAgent: filters.userAgent,
    startedFrom: startedRange.from,
    startedTo: startedRange.to,
  })
  const { data: logs, loadError, loading } = tableResults(logsQuery)

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const locale = i18n.resolvedLanguage ?? i18n.language
  const area = session ? areaForRole(session.role) : ''
  const resetConnections = useResetClientSubscriptionConnections()

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ClientConnectionLogColumnKey>({
      keys: spec.columns,
      defaults: spec.widths,
      storageKey: spec.storageKey,
    })

  const refreshRef = useRef<() => void>(() => {})

  useEffect(() => {
    refreshRef.current = () => {
      void logsQuery.refetch()
    }
  })

  useEffect(() => {
    if (!autoRefresh) return

    const timer = setInterval(() => refreshRef.current(), AUTO_REFRESH_MS)

    return () => clearInterval(timer)
  }, [autoRefresh])

  const choose = (key: string, value: string | null | undefined) =>
    setSearchParams(withFilter(searchParams, key, value), { replace: true })

  const chooseKind = (value: ConnectionStreamKind) =>
    setSearchParams(withFilter(searchParams, 'kind', value === 'video' ? null : value), {
      replace: true,
    })

  const chooseRange = (value: [Dayjs | null, Dayjs | null] | null) => {
    const range = value ? rangeFromPicker(value, timeZone) : { from: null, to: null }
    const withFrom = withFilter(searchParams, STARTED_FROM_KEY, range.from)

    setSearchParams(withFilter(withFrom, STARTED_TO_KEY, range.to), { replace: true })
  }

  const resizer = (key: ClientConnectionLogColumnKey): ResizableHeaderCellProps =>
    handleFor(
      key,
      t('connectionLogs.resizeColumn', { column: t(`connectionLogs.columns.${key}`) }),
    )

  const confirmResetConnections = (log: ClientConnectionLog) =>
    modal.confirm({
      title: t('subscriptions.resetConnectionsConfirmTitle'),
      content: t('subscriptions.resetConnectionsConfirmBody', {
        name: log.subscriptionId.slice(0, 8),
        id: log.subscriptionId,
      }),
      okText: t('subscriptions.resetConnectionsConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: async () => {
        try {
          const result = await resetConnections.mutateAsync({ id: log.subscriptionId })

          message.success(t('subscriptions.resetConnectionsSuccess', { count: result.resetCount }))
          void logsQuery.refetch()
        } catch (error) {
          message.error(messageForError(error))
        }
      },
    })

  const subscriptionCell = (log: ClientConnectionLog) => (
    <Typography.Link onClick={() => navigate(clientSubscriptionPath(area, log.subscriptionId))}>
      {log.subscriptionId.slice(0, 8)}…
    </Typography.Link>
  )

  const streamCell = (log: ClientConnectionLog) =>
    log.streamTitle === null ? <span style={{ opacity: 0.75 }}>—</span> : <span>{log.streamTitle}</span>

  const columns: TableColumnsType<ClientConnectionLog> = [
    {
      title: t('connectionLogs.columns.subscription'),
      dataIndex: 'subscriptionId',
      key: 'subscription',
      width: widths.subscription,
      onHeaderCell: () => resizer('subscription'),
      render: (_, log) => subscriptionCell(log),
    },
    {
      title: t('connectionLogs.columns.stream'),
      dataIndex: 'streamTitle',
      key: 'stream',
      width: widths.stream,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('stream'),
      render: (_, log) => streamCell(log),
    },
    {
      title: t('connectionLogs.columns.network'),
      key: 'network',
      width: widths.network,
      onHeaderCell: () => resizer('network'),
      render: (_, log) => <ConnectionNetworkCell log={log} locale={locale} onFilter={choose} />,
    },
    {
      title: t('connectionLogs.columns.agent'),
      dataIndex: 'userAgent',
      key: 'agent',
      width: widths.agent,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('agent'),
      render: (value: string | null) => (
        <UserAgentCell value={value} onFilter={(agent) => choose('userAgent', agent)} />
      ),
    },
    {
      title: t('connectionLogs.columns.startedAt'),
      dataIndex: 'startedAt',
      key: 'startedAt',
      width: widths.startedAt,
      sorter: true,
      sortOrder: table.orderOf('startedAt'),
      onHeaderCell: () => resizer('startedAt'),
      render: (value: string) => formatTimestamp(value, locale, timeZone),
    },
    ...(spec.showsEnd
      ? [
          {
            title: t('connectionLogs.columns.endedAt'),
            dataIndex: 'endedAt',
            key: 'endedAt',
            width: widths.endedAt,
            sorter: true,
            sortOrder: table.orderOf('endedAt'),
            onHeaderCell: () => resizer('endedAt'),
            render: (value: string | null, log: ClientConnectionLog) => {
              if (value === null) {
                return (
                  <Tag color="processing" style={{ marginInlineEnd: 0 }}>
                    {t('connectionLogs.live')}
                  </Tag>
                )
              }

              return (
                <Space size={4} wrap>
                  <span>{formatTimestamp(value, locale, timeZone)}</span>
                  <span style={{ opacity: 0.75 }}>
                    (
                    {durationText(log.startedAt, log.endedAt, {
                      hour: t('connectionLogs.duration.hour'),
                      minute: t('connectionLogs.duration.minute'),
                      second: t('connectionLogs.duration.second'),
                    })}
                    )
                  </span>
                </Space>
              )
            },
          } satisfies TableColumnsType<ClientConnectionLog>[number],
        ]
      : []),
    ...(spec.showsEnd
      ? []
      : [
          {
            title: t('connectionLogs.columns.actions'),
            key: 'actions',
            width: widths.actions,
            onHeaderCell: () => resizer('actions'),
            render: (_, log) => {
              // Resetting acts on the caller's own subscription, so the client surface needs no
              // permission check; the server narrows ownership by the token subject.
              const actions: RowAction[] = [
                {
                  key: 'reset-connections',
                  label: t('subscriptions.actions.resetConnections'),
                  icon: <StopOutlined />,
                  onClick: () => confirmResetConnections(log),
                },
              ]

              return <RowActions actions={actions} />
            },
          } satisfies TableColumnsType<ClientConnectionLog>[number],
        ]),
  ]

  const activeFilters: { key: string; label: string; clear?: () => void }[] = []

  if (startedRange.from || startedRange.to) {
    const from = formatDay(startedRange.from, locale, timeZone)
    const to = formatDay(startedRange.to, locale, timeZone)
    const label =
      from && to
        ? t('connectionLogs.filters.startedRange', { from, to })
        : from
          ? t('connectionLogs.filters.startedRangeFrom', { from })
          : t('connectionLogs.filters.startedRangeTo', { to })

    activeFilters.push({ key: 'startedRange', label, clear: () => chooseRange(null) })
  }

  if (filters.country) {
    activeFilters.push({
      key: 'country',
      label: t('connectionLogs.filters.country', { value: filters.country }),
    })
  }
  if (filters.ip) {
    activeFilters.push({ key: 'ip', label: t('connectionLogs.filters.ip', { value: filters.ip }) })
  }
  if (filters.isp) {
    activeFilters.push({
      key: 'isp',
      label: t('connectionLogs.filters.isp', { value: filters.isp }),
    })
  }
  if (filters.userAgent) {
    activeFilters.push({
      key: 'userAgent',
      label: t('connectionLogs.filters.userAgent', { value: filters.userAgent }),
    })
  }
  if (filters.subscriptionId) {
    activeFilters.push({
      key: 'subscriptionId',
      label: t('connectionLogs.filters.subscription', {
        value: `${filters.subscriptionId.slice(0, 8)}…`,
      }),
    })
  }

  const filtered = Boolean(table.query.search) || activeFilters.length > 0
  const refreshTip = `${t(autoRefresh ? 'connectionLogs.pauseRefresh' : 'connectionLogs.resumeRefresh')} (${t('connectionLogs.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  const kindOptions = useMemo(
    () =>
      KINDS.map((value) => ({
        value,
        label: t(`connectionLogs.kinds.${value}`),
      })),
    [t],
  )

  return (
    <Card
      className="page-card"
      title={t(`clientConnectionLogs.titles.${mode}`)}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          {hinted(
            refreshTip,
            <Button
              icon={autoRefresh ? <PauseCircleOutlined /> : <ReloadOutlined />}
              aria-label={refreshTip}
              onClick={() => setAutoRefresh((current) => !current)}
            />,
          )}
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="connectionLogs.searchLabel"
            placeholderKey="connectionLogs.searchPlaceholder"
            width={190}
          />
          <ResetColumnWidths
            label={t('connectionLogs.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <div style={{ marginBottom: 12 }}>
        <Segmented
          aria-label={t('connectionLogs.kindLabel')}
          value={kind}
          options={kindOptions}
          onChange={(value) => chooseKind(value as ConnectionStreamKind)}
        />
      </div>

      {spec.showsStartRange && (
        <div style={{ marginBottom: 12 }}>
          <DatePicker.RangePicker
            allowClear
            aria-label={t('connectionLogs.filterStartedRange')}
            style={{ width: 250 }}
            value={rangePickerValue(startedRange, timeZone)}
            placeholder={[
              t('connectionLogs.filterStartedFrom'),
              t('connectionLogs.filterStartedTo'),
            ]}
            onChange={(value) => chooseRange(value as [Dayjs | null, Dayjs | null] | null)}
          />
        </div>
      )}

      {activeFilters.length > 0 && (
        <Space wrap size={4} style={{ marginBottom: 12 }}>
          {activeFilters.map((filter) => (
            <Tag
              key={filter.key}
              closable
              onClose={(event) => {
                event.preventDefault()

                if (filter.clear) {
                  filter.clear()
                  return
                }

                choose(filter.key, null)
              }}
            >
              {filter.label}
            </Tag>
          ))}
        </Space>
      )}

      <ServerTable<ClientConnectionLog, ConnectionLogSortField>
        table={table}
        columns={columns}
        rows={logs?.items ?? []}
        total={logs?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void logsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'connectionLogs.noMatches' : 'connectionLogs.empty')}
        showTotal={(total, [from, to]) => t('connectionLogs.range', { from, to, total })}
      />
    </Card>
  )
}
