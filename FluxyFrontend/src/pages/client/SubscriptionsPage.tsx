import { useMemo, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { App, Card, Select, Space, Tag, Tooltip, Typography } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import {
  DownloadOutlined,
  HistoryOutlined,
  SettingOutlined,
  StopOutlined,
} from '@ant-design/icons'
import { SUBSCRIPTIONS_PAGE_SIZE } from '../../features/subscriptions/api'
import ClientServiceStrips from '../../features/subscriptions/components/ClientServiceStrips'
import PlaylistDownloadModal from '../../features/subscriptions/components/PlaylistDownloadModal'
import { playlistDownloadAvailability } from '../../features/subscriptions/playlistDownload'
import { useClientSubscriptions } from '../../features/subscriptions/hooks/queries'
import { useResetClientSubscriptionConnections } from '../../features/subscriptions/hooks/mutations'
import { SUBSCRIPTION_STATUSES } from '../../features/subscriptions/subscriptionOptions'
import type { ClientSubscription, SubscriptionStatus } from '../../features/subscriptions/types'
import { relativeExpiry } from '../../features/client-dashboard/expiry'
import {
  clientConnectionLogsPath,
  clientLiveConnectionsPath,
  clientSubscriptionPath,
} from '../../features/client-dashboard/links'
import { clientStatusTone } from '../../features/client-dashboard/usable'
import { useProfile } from '../../features/profile/hooks/queries'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { formatTimestamp } from '../../utils/dateFormat'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { tableResults } from '../../utils/tableResults'
import { enumParam, withFilter } from '../../utils/tableParams'
import { actionsColumnWidth } from '../../utils/tableWidths'
import { messageForError } from '../../utils/http'

type ClientSubscriptionColumnKey =
  | 'plan'
  | 'expiry'
  | 'activeConnections'
  | 'connections'
  | 'actions'

const COLUMN_KEYS: readonly ClientSubscriptionColumnKey[] = [
  'plan',
  'expiry',
  'activeConnections',
  'connections',
  'actions',
]

const CONNECTIONS_WIDTH = 150
const EXPIRY_WIDTH = 180
const ACTIONS_WIDTH = actionsColumnWidth(4)
const TABLE_WIDTH = 1190

const FIXED_COLUMN_WIDTHS = {
  expiry: EXPIRY_WIDTH,
  activeConnections: CONNECTIONS_WIDTH,
  connections: CONNECTIONS_WIDTH,
}

const DEFAULT_COLUMN_WIDTHS: Record<ClientSubscriptionColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  plan:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.subscriptions.columnWidths'

/**
 * The client's own subscriptions: read-only, no owner or issuer column, no selection, no bulk,
 * no add and no service write controls. The service strips are forced-open read-only rows.
 */
export default function SubscriptionsPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()
  const [searchParams, setSearchParams] = useSearchParams()
  const [playlistDownloadTarget, setPlaylistDownloadTarget] = useState<ClientSubscription | null>(null)
  const resetConnections = useResetClientSubscriptionConnections()

  const table = useServerTable<ClientSubscription, 'expireAt'>({
    defaultSort: { by: 'expireAt', order: 'asc' },
    sortFields: ['expireAt'],
    pageSize: SUBSCRIPTIONS_PAGE_SIZE,
  })

  const statusFilter = enumParam<SubscriptionStatus>(searchParams, 'status', SUBSCRIPTION_STATUSES)

  const subscriptionsQuery = useClientSubscriptions({
    ...table.query,
    status: statusFilter,
  })
  const { data: subscriptions, loadError, loading } = tableResults(subscriptionsQuery)

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const locale = i18n.resolvedLanguage ?? i18n.language
  const now = Date.now()
  const area = session ? areaForRole(session.role) : ''

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ClientSubscriptionColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const chooseStatus = (value: SubscriptionStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const resizer = (key: ClientSubscriptionColumnKey): ResizableHeaderCellProps =>
    handleFor(
      key,
      t('clientSubscriptions.resizeColumn', { column: t(`clientSubscriptions.columns.${key}`) }),
    )

  const expiryLabel = (expireAt: string | null): string => {
    if (expireAt === null) return t('subscriptions.neverExpires')

    return relativeExpiry(expireAt, now, locale) ?? formatTimestamp(expireAt, locale, timeZone)
  }

  const confirmResetConnections = (subscription: ClientSubscription) =>
    modal.confirm({
      title: t('subscriptions.resetConnectionsConfirmTitle'),
      content: t('subscriptions.resetConnectionsConfirmBody', {
        name: subscription.tariffPlanName ?? t('subscriptions.noPlan'),
        id: subscription.id,
      }),
      okText: t('subscriptions.resetConnectionsConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: async () => {
        try {
          const result = await resetConnections.mutateAsync({ id: subscription.id })

          message.success(t('subscriptions.resetConnectionsSuccess', { count: result.resetCount }))
          void subscriptionsQuery.refetch()
        } catch (error) {
          message.error(messageForError(error))
        }
      },
    })

  const columns: TableColumnsType<ClientSubscription> = [
    {
      title: t('clientSubscriptions.columns.plan'),
      key: 'plan',
      width: widths.plan,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('plan'),
      render: (_, subscription) => (
        <Space size={6} wrap>
          <span style={{ fontWeight: 500 }}>
            {subscription.tariffPlanName ?? t('subscriptions.noPlan')}
          </span>
          <Tag color={clientStatusTone(subscription.status)} style={{ marginInlineEnd: 0 }}>
            {t(`subscriptions.statuses.${subscription.status}`)}
          </Tag>
        </Space>
      ),
    },
    {
      title: t('clientSubscriptions.columns.expiry'),
      dataIndex: 'expireAt',
      key: 'expireAt',
      width: widths.expiry,
      sorter: true,
      sortOrder: table.orderOf('expireAt'),
      onHeaderCell: () => resizer('expiry'),
      render: (value: string | null) => (
        <Tooltip title={value ? formatTimestamp(value, locale, timeZone) : undefined}>
          <span>{expiryLabel(value)}</span>
        </Tooltip>
      ),
    },
    {
      title: t('clientSubscriptions.columns.activeConnections'),
      dataIndex: 'activeConnectionCount',
      key: 'activeConnections',
      width: widths.activeConnections,
      align: 'center',
      onHeaderCell: () => resizer('activeConnections'),
      render: (value: number, subscription: ClientSubscription) => {
        if (value === 0) {
          return (
            <span style={{ opacity: 0.75 }} aria-label={t('subscriptions.noActiveConnections')}>
              {value}
            </span>
          )
        }

        return (
          <Typography.Link
            onClick={() => navigate(clientLiveConnectionsPath(area, subscription.id))}
          >
            {value}
          </Typography.Link>
        )
      },
    },
    {
      title: t('clientSubscriptions.columns.connections'),
      dataIndex: 'maxConnections',
      key: 'connections',
      width: widths.connections,
      align: 'center',
      onHeaderCell: () => resizer('connections'),
      render: (value: number | null) =>
        value === null ? (
          <span style={{ opacity: 0.75 }}>{t('subscriptions.unlimited')}</span>
        ) : (
          value
        ),
    },
    {
      title: t('clientSubscriptions.columns.actions'),
      key: 'actions',
      width: widths.actions,
      onHeaderCell: () => resizer('actions'),
      render: (_, subscription) => {
        const downloadAvailability = playlistDownloadAvailability(subscription)
        const downloadLabel = downloadAvailability.canDownload
          ? t('subscriptions.playlistDownload.action')
          : downloadAvailability.disabledHintKey === 'noPlaylist'
            ? t('subscriptions.playlistDownload.noPlaylist')
            : t('subscriptions.playlistDownload.noCapability')

        const actions: RowAction[] = [
          {
            key: 'settings',
            label: t('clientSubscriptions.actions.settings'),
            icon: <SettingOutlined />,
            onClick: () => navigate(clientSubscriptionPath(area, subscription.id)),
          },
          {
            key: 'logs',
            label: t('clientSubscriptions.actions.logs'),
            icon: <HistoryOutlined />,
            onClick: () => navigate(clientConnectionLogsPath(area, subscription.id)),
          },
          // Downloading is a public read of the playlist; rows are already the caller's own. The
          // row's effective capability is the only gate and the matching hint explains a
          // disabled button instead of opening one the server would refuse.
          {
            key: 'download-playlist',
            label: downloadLabel,
            icon: <DownloadOutlined />,
            disabled: !downloadAvailability.canDownload,
            onClick: () => {
              if (downloadAvailability.canDownload) setPlaylistDownloadTarget(subscription)
            },
          },
          {
            key: 'reset-connections',
            label: t('subscriptions.actions.resetConnections'),
            icon: <StopOutlined />,
            onClick: () => confirmResetConnections(subscription),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  const statusOptions = useMemo(
    () =>
      SUBSCRIPTION_STATUSES.map((status) => ({
        value: status,
        label: t(`subscriptions.statuses.${status}`),
      })),
    [t],
  )

  const filtered = Boolean(table.query.search || statusFilter)

  const expandable = useMemo(
    () => ({
      showExpandColumn: false,
      expandedRowKeys: (subscriptions?.items ?? []).map((row) => row.id),
      expandIcon: () => null,
      expandRowByClick: false,
      expandedRowRender: (subscription: ClientSubscription) => (
        <div style={{ paddingBlock: 4 }}>
          <ClientServiceStrips subscription={subscription} />
        </div>
      ),
    }),
    [subscriptions?.items],
  )

  return (
    <Card
      className="page-card"
      title={t('clientSubscriptions.listTitle')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="clientSubscriptions.searchLabel"
            placeholderKey="clientSubscriptions.searchPlaceholder"
            width={190}
          />
          <Select
            allowClear
            aria-label={t('clientSubscriptions.filterAnyStatus')}
            style={{ width: 135 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('clientSubscriptions.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <ResetColumnWidths
            label={t('clientSubscriptions.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ClientSubscription, 'expireAt'>
        table={table}
        columns={columns}
        rows={subscriptions?.items ?? []}
        total={subscriptions?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void subscriptionsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'clientSubscriptions.noMatches' : 'clientSubscriptions.empty')}
        showTotal={(total, [from, to]) => t('clientSubscriptions.range', { from, to, total })}
        expandable={expandable}
      />

      {/* The shared playlist download dialog: one instance per page, about the row clicked. */}
      <PlaylistDownloadModal
        open={playlistDownloadTarget !== null}
        target={playlistDownloadTarget}
        onClose={() => setPlaylistDownloadTarget(null)}
      />
    </Card>
  )
}
