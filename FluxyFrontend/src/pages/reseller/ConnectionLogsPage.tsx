import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { App, Button, Card, DatePicker, Segmented, Select, Space, Tag, Typography } from 'antd'
import type { TableColumnsType } from 'antd'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { PauseCircleOutlined, ReloadOutlined, StopOutlined } from '@ant-design/icons'
import { CONNECTION_LOGS_PAGE_SIZE } from '../../features/connection-logs/api'
import type { ConnectionLogSortField, ConnectionLogState } from '../../features/connection-logs/api'
import type { ConnectionLog, ConnectionStreamKind } from '../../features/connection-logs/types'
import { durationText } from '../../features/connection-logs/duration'
import {
  STARTED_FROM_KEY,
  STARTED_TO_KEY,
  rangeFromPicker,
  rangePickerValue,
  startRangeForMode,
} from '../../features/connection-logs/startRange'
import {
  ACTIVITY_COLUMN_KEYS,
  ACTIVITY_COLUMN_WIDTHS,
  LIVE_COLUMN_KEYS,
  LIVE_COLUMN_WIDTHS,
} from '../../features/connection-logs/layout'
import type { ConnectionLogColumnKey } from '../../features/connection-logs/layout'
import ConnectionNetworkCell from '../../features/connection-logs/components/ConnectionNetworkCell'
import UserAgentCell from '../../components/table/UserAgentCell'
import { useResellerConnectionLogs } from '../../features/connection-logs/hooks/queries'
import { useResellerSubscriptionOwners } from '../../features/subscriptions/hooks/queries'
import { useResetResellerSubscriptionConnections } from '../../features/subscriptions/hooks/mutations'
import { useProfile } from '../../features/profile/hooks/queries'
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

/** How often the table re-reads itself while the toggle below is on, in milliseconds. */
const AUTO_REFRESH_MS = 30_000

/** The content families the screen offers, in the order the segmented control draws them. */
const KINDS: readonly ConnectionStreamKind[] = ['video', 'audio', 'vod', 'series', 'timeshift']

/**
 * The two modes of this page, keyed by the menu item that opens them - the admin page's own map,
 * restated here because a reseller page is a page of its own and may not import another page.
 *
 * The keys are the same `nav.items.liveConnections` / `nav.items.subscriptionActivity` the router
 * hands over as `sectionKey`. **An unknown key is a throw, not a fallback** - a key renamed on the
 * menu side only must fail the render rather than draw one list under the other's heading.
 */
const SECTION_MODES: Record<string, ConnectionLogMode> = {
  'nav.items.liveConnections': 'live',
  'nav.items.subscriptionActivity': 'activity',
}

/**
 * What each mode asks the endpoint for and the columns it draws. The column list and the widths are
 * **the admin page's**, from `features/connection-logs/layout.ts` - the two screens read the same
 * row and must not disagree about how wide a column is - while the storage key is the reseller's
 * own, so a width stored here never lands in the admin tile or vice versa.
 */
interface ConnectionLogModeSpec {
  state: ConnectionLogState
  showsEnd: boolean
  showsStartRange: boolean
  columns: readonly ConnectionLogColumnKey[]
  widths: Record<ConnectionLogColumnKey, number>
  storageKey: string
}

const MODE_SPECS: Record<ConnectionLogMode, ConnectionLogModeSpec> = {
  live: {
    state: 'live',
    showsEnd: false,
    showsStartRange: false,
    columns: LIVE_COLUMN_KEYS,
    widths: LIVE_COLUMN_WIDTHS,
    storageKey: 'fluxy.reseller.connectionLogs.live.columnWidths',
  },
  activity: {
    state: 'all',
    showsEnd: true,
    showsStartRange: true,
    columns: ACTIVITY_COLUMN_KEYS,
    widths: ACTIVITY_COLUMN_WIDTHS,
    storageKey: 'fluxy.reseller.connectionLogs.activity.columnWidths',
  },
}

type ConnectionLogMode = 'live' | 'activity'

/** The address filters this page reads, beyond the shared five parameters. */
const FILTER_KEYS = [
  'country',
  'ip',
  'isp',
  'userAgent',
  'subscriptionId',
  'ownerId',
  'streamId',
  'serverId',
] as const

type FilterKey = (typeof FILTER_KEYS)[number]

/**
 * The reseller's connection log - one component behind its two menu entries, read-only.
 *
 * `/reseller/live-connections` opens the sessions still running (no end column, a disabled kill
 * stub); `/reseller/connection-logs` opens the whole log (an end column, no actions column). It
 * reads `/reseller/connection-logs`, whose subject is forced to the caller by the server, so only
 * connections under the caller's own subscriptions appear. **There is no clear-all** - the whole-
 * table `DELETE` is `admin/connection-logs`'s alone - and the owner picker is restricted to the
 * owners of the caller's own subscriptions.
 *
 * The shell resolves the section key and hands the mode to a keyed screen, for the reason the admin
 * page documents: both entries render this module, so react-router changes the props of a mounted
 * component rather than remounting it, and every `useState` inside would survive the switch.
 */
export default function ConnectionLogsPage({ sectionKey }: { sectionKey: string }) {
  const mode = SECTION_MODES[sectionKey]

  if (!mode) {
    throw new Error(`ResellerConnectionLogsPage: unknown section key "${sectionKey}".`)
  }

  return <ConnectionLogScreen key={mode} mode={mode} />
}

function ConnectionLogScreen({ mode }: { mode: ConnectionLogMode }) {
  const { t, i18n } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()

  const spec = MODE_SPECS[mode]

  const table = useServerTable<ConnectionLog, ConnectionLogSortField>({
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

  const logsQuery = useResellerConnectionLogs({
    kind,
    state: spec.state,
    ...table.query,
    subscriptionId: filters.subscriptionId,
    ownerId: filters.ownerId,
    streamId: filters.streamId,
    serverId: filters.serverId,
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
  const resetConnections = useResetResellerSubscriptionConnections()

  // The owner picker: restricted to the owners of the caller's own subscriptions, which is exactly
  // the set a reseller connection can belong to.
  const ownersQuery = useResellerSubscriptionOwners()
  const ownerOptions: { value: string; label: string }[] = useMemo(
    () => (ownersQuery.data ?? []).map((owner) => ({ value: owner.id, label: owner.username })),
    [ownersQuery.data],
  )

  const area = session ? areaForRole(session.role) : ''

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ConnectionLogColumnKey>({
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

  const chooseKind = (value: ConnectionStreamKind) => {
    const next = withFilter(searchParams, 'kind', value === 'video' ? null : value)
    next.delete('streamId')
    setSearchParams(next, { replace: true })
  }

  const chooseRange = (value: [Dayjs | null, Dayjs | null] | null) => {
    const range = value ? rangeFromPicker(value, timeZone) : { from: null, to: null }
    const withFrom = withFilter(searchParams, STARTED_FROM_KEY, range.from)

    setSearchParams(withFilter(withFrom, STARTED_TO_KEY, range.to), { replace: true })
  }

  const resizer = (key: ConnectionLogColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('connectionLogs.resizeColumn', { column: t(`connectionLogs.columns.${key}`) }))

  const confirmResetConnections = (log: ConnectionLog) =>
    modal.confirm({
      title: t('subscriptions.resetConnectionsConfirmTitle'),
      content: t('subscriptions.resetConnectionsConfirmBody', {
        name: log.username,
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

  /** The subscription cell: the identifier, linked to its reseller edit form. */
  const subscriptionCell = (log: ConnectionLog) => (
    <Typography.Link onClick={() => navigate(`${area}/subscriptions/${log.subscriptionId}`)}>
      {log.subscriptionId.slice(0, 8)}…
    </Typography.Link>
  )

  /** The owner's login name - plain text: the reseller has no account page to open. */
  const userCell = (log: ConnectionLog) => <span>{log.username}</span>

  /** The stream title - plain text: the reseller has no stream pages. */
  const streamCell = (log: ConnectionLog) =>
    log.streamTitle === null ? <span style={{ opacity: 0.75 }}>—</span> : <span>{log.streamTitle}</span>

  const columns: TableColumnsType<ConnectionLog> = [
    {
      title: t('connectionLogs.columns.subscription'),
      dataIndex: 'subscriptionId',
      key: 'subscription',
      width: widths.subscription,
      onHeaderCell: () => resizer('subscription'),
      render: (_, log) => subscriptionCell(log),
    },
    {
      title: t('connectionLogs.columns.user'),
      dataIndex: 'username',
      key: 'user',
      width: widths.user,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('user'),
      render: (_, log) => userCell(log),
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
            render: (value: string | null, log: ConnectionLog) => {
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
          } satisfies TableColumnsType<ConnectionLog>[number],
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
              // The reset lives on the subscription resource, so the confirmation names the
              // subscription behind this row; the role gate is the class policy and ownership is
              // enforced by the server.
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
          } satisfies TableColumnsType<ConnectionLog>[number],
        ]),
  ]

  const ownerFilterLabel =
    ownerOptions.find((option) => option.value === filters.ownerId)?.label ?? filters.ownerId

  const activeFilters: { key: string; label: string; clear?: () => void }[] = []

  if (startedRange.from || startedRange.to) {
    const from = formatDay(startedRange.from, locale, timeZone)
    const to = formatDay(startedRange.to, locale, timeZone)

    const label = from && to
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
  if (filters.ownerId) {
    activeFilters.push({
      key: 'ownerId',
      label: t('connectionLogs.filters.owner', { value: ownerFilterLabel }),
    })
  }

  const filtered = Boolean(table.query.search) || activeFilters.length > 0

  const refreshTip = `${t(autoRefresh ? 'connectionLogs.pauseRefresh' : 'connectionLogs.resumeRefresh')} (${t('connectionLogs.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  return (
    <Card
      className="page-card"
      title={t(`connectionLogs.titles.${mode}`)}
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
          <Select
            allowClear
            showSearch
            aria-label={t('connectionLogs.filterAnyOwner')}
            style={{ width: 150 }}
            value={filters.ownerId ?? undefined}
            options={ownerOptions}
            placeholder={t('connectionLogs.filterAnyOwner')}
            optionFilterProp="label"
            onChange={(value) => choose('ownerId', value)}
          />
          <ResetColumnWidths
            label={t('connectionLogs.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      {/* The start-time range is the activity view's alone and a row of its own: too wide for the
          card head. The live view draws no control and sends neither bound. */}
      <div style={{ marginBottom: 12 }}>
        <Segmented
          aria-label={t('connectionLogs.kindLabel')}
          value={kind}
          options={KINDS.map((value) => ({
            value,
            label: t(`connectionLogs.kinds.${value}`),
          }))}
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

      <ServerTable<ConnectionLog, ConnectionLogSortField>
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
