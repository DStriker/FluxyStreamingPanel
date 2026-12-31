import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { App, Button, Card, Dropdown, Form, Input, Modal, Select, Space, Tag, Typography } from 'antd'
import type { MenuProps, TableColumnsType } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import {
  CalendarOutlined,
  ClearOutlined,
  CloudServerOutlined,
  DesktopOutlined,
  DownloadOutlined,
  EditOutlined,
  HistoryOutlined,
  MoreOutlined,
  PauseCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  StopOutlined,
  UnorderedListOutlined,
  UsbOutlined,
} from '@ant-design/icons'
import { SUBSCRIPTIONS_PAGE_SIZE } from '../../features/subscriptions/api'
import type { ResellerBulkAction } from '../../features/subscriptions/api'
import { isMac, replacesPlaylistId } from '../../features/subscriptions/subscriptionRules'
import { projectedExpiry } from '../../features/subscriptions/prolongPreview'
import SubscriptionSubrows from '../../features/subscriptions/components/SubscriptionSubrows'
import PlaylistDownloadModal from '../../features/subscriptions/components/PlaylistDownloadModal'
import { playlistDownloadAvailability } from '../../features/subscriptions/playlistDownload'
import type { PlaylistDownloadTarget } from '../../features/subscriptions/playlistDownload'
import type {
  SubscriptionMacKind,
  SubscriptionsListActions,
} from '../../features/subscriptions/components/SubscriptionsListContext'
import { SubscriptionsListContext } from '../../features/subscriptions/components/SubscriptionsListContext'
import type {
  ResellerSubscription,
  Subscription,
  SubscriptionStatus,
} from '../../features/subscriptions/types'
import { SUBSCRIPTION_STATUSES } from '../../features/subscriptions/subscriptionOptions'
import { useProfile } from '../../features/profile/hooks/queries'
import { useResellerSubscriptionOwners, useResellerSubscriptions } from '../../features/subscriptions/hooks/queries'
import {
  useBulkResellerSubscriptions,
  useGenerateResellerPlaylistId,
  useProlongResellerSubscription,
  useResetResellerSubscriptionConnections,
  useUpdateResellerSubscription,
} from '../../features/subscriptions/hooks/mutations'
import { useResellerServerOptions } from '../../features/servers/hooks/queries'
import { hinted } from '../../utils/hinted'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { tableResults } from '../../utils/tableResults'
import { enumParam, withFilter } from '../../utils/tableParams'
import { actionsColumnWidth } from '../../utils/tableWidths'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../components/table'
import { useBulkAction, useColumnWidths, useRowAction, useServerTable } from '../../hooks/table'
import { formatTimestamp } from '../../utils/dateFormat'
import { SORT_DIRECTIONS } from '../../utils/tableSort'
import { ApiError, messageForError, successTextFor } from '../../utils/http'

/** How often the table re-reads itself while the toggle below is on, in milliseconds. */
const AUTO_REFRESH_MS = 30_000

/**
 * The five columns the reseller table draws - the admin row minus the issuer.
 *
 * Every row is the caller's own, so an issuer column would name one account on every line and has
 * no filter beside it either. The owner stays, because the reseller sells to itself and to clients
 * and the table draws whose subscription each row is.
 */
type ResellerSubscriptionColumnKey =
  | 'name'
  | 'expiry'
  | 'activeConnections'
  | 'connections'
  | 'actions'

const COLUMN_KEYS: readonly ResellerSubscriptionColumnKey[] = [
  'name',
  'expiry',
  'activeConnections',
  'connections',
  'actions',
]

/**
 * The width each column starts at, summing to **1190**; the selection column takes them to the
 * same **1230** the admin tables reach. The name column takes the remainder because it is the
 * two-line cell the table is read by; the two connection columns share one width (they are read
 * as one thought, "3 of 5"); the actions column is exactly as wide as the five buttons a row
 * draws (edit, extend, show activity, download playlist, reset active connections).
 */
const CONNECTIONS_COLUMN_WIDTH = 134
const ACTIONS_WIDTH = actionsColumnWidth(5)
const TABLE_WIDTH = 1190

const FIXED_COLUMN_WIDTHS = {
  expiry: 170,
  connections: CONNECTIONS_COLUMN_WIDTH,
  activeConnections: CONNECTIONS_COLUMN_WIDTH,
}

const DEFAULT_COLUMN_WIDTHS: Record<ResellerSubscriptionColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.subscriptions.columnWidths'

/** The status tag's colour, which describes a state rather than ranking them. */
const STATUS_COLOR: Record<SubscriptionStatus, string> = {
  active: 'green',
  trial: 'gold',
  blocked: 'red',
  expired: 'red',
}

/** Which MAC dialog is open, and the row it is about. */
interface MacDialogState {
  subscription: Subscription
  kind: SubscriptionMacKind
}

/** The bulk dialog that asks for a server. */
type BulkDialog = 'server'

/** The structural playlist download target of one reseller row (plan presence from its plan id). */
const playlistTarget = (subscription: ResellerSubscription): PlaylistDownloadTarget => ({
  playlistId: subscription.playlistId,
  enigma2Mac: subscription.enigma2Mac,
  hasPlan: subscription.tariffPlanId !== null,
  supportsPlaylist: subscription.supportsPlaylist,
  supportsEnigma2: subscription.supportsEnigma2,
  supportsMag: subscription.supportsMag,
  outputFormats: subscription.outputFormats,
})

/**
 * The reseller's own subscriptions table - the page behind `nav.items.subscriptionsManage`.
 *
 * The admin table's skeleton with the reseller's differences, which are all absences: no issuer
 * column and no issuer filter, **no block and no delete** (they do not exist on this surface), and
 * a bulk menu of exactly six actions. The owner is plain text - the reseller has no account page
 * to open - while the plan name links to the reseller price list. The service strips are the shared
 * component, drawn with a context that omits `magEvents`/`sendEvent`, so the MAG-events actions do
 * not appear on this list at all.
 */
export default function SubscriptionsPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()

  const table = useServerTable<ResellerSubscription, 'createdAt' | 'expireAt'>({
    defaultSort: { by: 'createdAt', order: 'desc' },
    sortFields: ['createdAt', 'expireAt'],
    pageSize: SUBSCRIPTIONS_PAGE_SIZE,
  })

  const [searchParams, setSearchParams] = useSearchParams()
  const ownerFilter = searchParams.get('ownerId') || null
  const statusFilter = enumParam<SubscriptionStatus>(searchParams, 'status', SUBSCRIPTION_STATUSES)

  const [autoRefresh, setAutoRefresh] = useState(true)

  const subscriptionsQuery = useResellerSubscriptions({
    ...table.query,
    ownerId: ownerFilter,
    status: statusFilter,
  })
  const { data: subscriptions, loadError, loading } = tableResults(subscriptionsQuery)

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const language = i18n.resolvedLanguage ?? i18n.language

  // The owner filter's options and the bulk server picker, each in a query of its own so a
  // failure of one leaves the other standing. Both go through the reseller routes - the admin
  // ones 403 a reseller while a probe still passes, which is why these pages are not reused.
  const ownersQuery = useResellerSubscriptionOwners()
  const ownerOptions = useMemo(
    () => (ownersQuery.data ?? []).map((owner) => ({ value: owner.id, label: owner.username })),
    [ownersQuery.data],
  )

  const serversQuery = useResellerServerOptions()
  const serverOptions = useMemo(
    () => (serversQuery.data ?? []).map((server) => ({ value: server.id, label: server.name })),
    [serversQuery.data],
  )

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ResellerSubscriptionColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''
  // A reseller always may work its own rows: the reseller surface has no permission grant to
  // stack on the role, so there is nothing to test but the role the page is already behind.
  const canEdit = session?.role === 'Reseller'

  const update = useUpdateResellerSubscription()
  const prolong = useProlongResellerSubscription()
  const resetConnections = useResetResellerSubscriptionConnections()
  const generatePlaylistId = useGenerateResellerPlaylistId()
  const bulk = useBulkResellerSubscriptions()

  const { busyId, runAction } = useRowAction<ResellerSubscription>({
    refetch: () => void subscriptionsQuery.refetch(),
    rows: subscriptions?.items,
    page: table.page,
    setPage: table.setPage,
  })

  const { selectedIds, setSelectedIds, bulkBusy, applyBulk } = useBulkAction({
    rows: subscriptions?.items,
    refetch: () => void subscriptionsQuery.refetch(),
    partialTitleKey: 'resellerSubscriptions.bulk.partialTitle',
  })

  const [macForm] = Form.useForm<{ mac: string }>()
  const [macDialog, setMacDialog] = useState<MacDialogState | null>(null)
  const [macValue, setMacValue] = useState('')
  const [bulkDialog, setBulkDialog] = useState<BulkDialog | null>(null)
  const [bulkServerId, setBulkServerId] = useState<string | null>(null)

  /**
   * The shared «Download playlist» dialog and the row it is about. The target is memoized from
   * the row so the modal's reset effect sees one stable object while the dialog stays open.
   */
  const [playlistDownloadTarget, setPlaylistDownloadTarget] = useState<ResellerSubscription | null>(null)
  const playlistDownload = useMemo(
    () => (playlistDownloadTarget ? playlistTarget(playlistDownloadTarget) : null),
    [playlistDownloadTarget],
  )

  const closeMacDialog = () => {
    setMacDialog(null)
    setMacValue('')
    macForm.resetFields()
  }

  const closeBulkDialog = () => {
    setBulkDialog(null)
    setBulkServerId(null)
  }

  const refreshRef = useRef<() => void>(() => {})

  useEffect(() => {
    refreshRef.current = () => {
      void subscriptionsQuery.refetch()
    }
  })

  useEffect(() => {
    if (!autoRefresh) return

    const timer = setInterval(() => refreshRef.current(), AUTO_REFRESH_MS)

    return () => clearInterval(timer)
  }, [autoRefresh])

  const chooseOwner = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'ownerId', value), { replace: true })

  const chooseStatus = (value: SubscriptionStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const resizer = (key: ResellerSubscriptionColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('resellerSubscriptions.resizeColumn', { column: t(`resellerSubscriptions.columns.${key}`) }))

  /**
   * The last-service refusal, as a plain sentence - the admin page's single-row wording, drawn
   * from a reseller key. A strip action is a click on one row, so the bulk summary is the wrong
   * sentence for it.
   */
  const refuseLastService = () =>
    void message.error({
      content: t('resellerSubscriptions.lastServiceBody'),
      key: 'reseller-subscription-last-service',
    })

  const isLastServiceRefusal = (error: unknown): boolean =>
    error instanceof ApiError &&
    error.errors !== null &&
    ['playlistId', 'magMac', 'enigma2Mac'].some((field) => field in error.errors!)

  /**
   * Clears one service field and reports the outcome in single-row words. An empty string is the
   * contract's "clear", which is what makes one request express both a change and a removal.
   */
  const clearField = async (
    subscription: Subscription,
    patch: { playlistId?: string; magMac?: string; enigma2Mac?: string },
  ) => {
    try {
      const answer = await update.mutateAsync({ id: subscription.id, patch })
      message.success(successTextFor(answer))
      void subscriptionsQuery.refetch()
    } catch (error) {
      if (isLastServiceRefusal(error)) {
        refuseLastService()
        return
      }

      message.error(messageForError(error))
    }
  }

  /**
   * Mints a playlist id and stores it on one subscription. Replacing an existing id asks first -
   * a row that already holds a playlist loses something the moment the patch lands, while the add
   * line on a row with none loses nothing.
   */
  const mintPlaylist = (subscription: Subscription) => {
    const currentPlaylistId = subscription.playlistId

    const run = async () => {
      try {
        const answer = await generatePlaylistId.mutateAsync({})
        await update.mutateAsync({ id: subscription.id, patch: { playlistId: answer.playlistId } })
        void subscriptionsQuery.refetch()
      } catch (error) {
        message.error(messageForError(error))
      }
    }

    if (!replacesPlaylistId(currentPlaylistId)) {
      void run()
      return
    }

    modal.confirm({
      title: t('resellerSubscriptions.playlistRegenerateConfirmTitle'),
      content: t('resellerSubscriptions.playlistRegenerateConfirmBody', {
        playlistId: currentPlaylistId,
      }),
      okText: t('resellerSubscriptions.playlistRegenerateConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: run,
    })
  }

  /**
   * Resets every active connection of one owned subscription after asking, naming the row and
   * stating that all active connections are ended and any live stream is cancelled.
   */
  const confirmResetConnections = (subscription: ResellerSubscription) =>
    modal.confirm({
      title: t('subscriptions.resetConnectionsConfirmTitle'),
      content: t('subscriptions.resetConnectionsConfirmBody', {
        name: subscription.username,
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

  /**
   * The actions one row's service strips perform. No `magEvents`/`sendEvent`: the reseller has no
   * MAG-events journal, and the shared strip draws neither button when its handler is absent.
   */
  const listActions: SubscriptionsListActions = {
    canEdit,
    copy: (value) => {
      void navigator.clipboard?.writeText(value)
      void message.success(t('resellerSubscriptions.services.copied'))
    },
    regenerate: (subscription) => mintPlaylist(subscription),
    addPlaylist: (subscription) => mintPlaylist(subscription),
    changeMac: (subscription, kind) => {
      const current = kind === 'mag' ? (subscription.magMac ?? '') : (subscription.enigma2Mac ?? '')
      setMacDialog({ subscription, kind })
      setMacValue(current)
      macForm.setFieldsValue({ mac: current })
    },
    clearPlaylist: (subscription) => clearField(subscription, { playlistId: '' }),
    clearMag: (subscription) => clearField(subscription, { magMac: '' }),
    clearEnigma2: (subscription) => clearField(subscription, { enigma2Mac: '' }),
  }

  const saveMac = () => {
    if (!macDialog) return

    const value = ((macForm.getFieldValue('mac') as string | undefined) ?? macValue).trim()

    void runAction(
      () =>
        update.mutateAsync({
          id: macDialog.subscription.id,
          patch: macDialog.kind === 'mag' ? { magMac: value } : { enigma2Mac: value },
        }),
      macDialog.subscription,
    )

    closeMacDialog()
  }

  /** Runs one operation over the selection: the ids, the reporting and the re-read are the hook's. */
  const runBulk = (payload: Omit<Parameters<typeof bulk.mutateAsync>[0]['payload'], 'ids'>, onSettled?: () => void) =>
    applyBulk(
      () => bulk.mutateAsync({ payload: { ...payload, ids: selectedIds.map(String) } }),
      onSettled,
    )

  /**
   * Prolongs one row, naming the date it moves to and the credit it charges.
   *
   * A prolongation moves a date that may already have been extended on purpose, and clicking again
   * does not undo it - so the question states the outcome rather than repeating the verb. The date
   * is `projectedExpiry`'s - the same `max(now, expiry) + plan duration` rule the server applies -
   * and the cost is the row's own `tariffPlanCost`, carried on the list row so the dialog costs no
   * request.
   */
  const confirmProlong = (subscription: ResellerSubscription) => {
    const projected = projectedExpiry(subscription, dayjs())

    modal.confirm({
      title: t('resellerSubscriptions.prolongConfirmTitle'),
      content: projected
        ? t('resellerSubscriptions.prolongConfirmBody', {
            name: subscription.username,
            expiry: formatTimestamp(projected.toISOString(), language, timeZone),
            plan: subscription.tariffPlanName ?? t('resellerSubscriptions.noPlan'),
            cost: subscription.tariffPlanCost ?? 0,
          })
        : t('resellerSubscriptions.prolongNoDateBody', { name: subscription.username }),
      okText: t('resellerSubscriptions.prolongConfirmOk'),
      cancelText: t('actions.cancel'),
      onOk: () =>
        runAction(() => prolong.mutateAsync({ id: subscription.id }), subscription),
    })
  }

  /**
   * The same question over a selection. No date: each row is extended by its own plan's duration
   * from its own expiry and charged its own cost, so a selection of two rows has two answers. The
   * sentence names the rule instead.
   */
  const confirmBulkProlong = () => {
    modal.confirm({
      title: t('resellerSubscriptions.bulk.prolongTitle', { count: selectedIds.length }),
      content: t('resellerSubscriptions.bulk.prolongBody'),
      okText: t('resellerSubscriptions.prolongConfirmOk'),
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'prolong' }),
    })
  }

  /**
   * Asks before clearing the preferred server of a selection, the one bulk operation whose whole
   * content is a removal.
   */
  const confirmBulkClearServer = () => {
    modal.confirm({
      title: t('resellerSubscriptions.bulk.clearServerTitle', { count: selectedIds.length }),
      content: t('resellerSubscriptions.bulk.clearServerBody'),
      okText: t('resellerSubscriptions.bulk.clearServerOk'),
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'clear-server' }),
    })
  }

  /**
   * The six actions, and no more. `change-tariff`, `change-creator`, `delete` and `block-owner` are
   * absent: the server refuses them by name, so a menu item for one would be a button whose request
   * cannot land. The two ops that ask for a value or are irreversible open a dialog; the three
   * clears and the prolong run from the menu (the prolong through its confirmation).
   */
  const onBulkMenu: MenuProps['onClick'] = ({ key }) => {
    switch (key as ResellerBulkAction) {
      case 'prolong':
        confirmBulkProlong()
        break
      case 'change-server':
        setBulkDialog('server')
        break
      case 'clear-server':
        confirmBulkClearServer()
        break
      case 'delete-playlist':
        runBulk({ action: 'delete-playlist' })
        break
      case 'delete-mag':
        runBulk({ action: 'delete-mag' })
        break
      case 'delete-enigma2':
        runBulk({ action: 'delete-enigma2' })
        break
    }
  }

  const bulkItems = useMemo<MenuProps['items']>(
    () => [
      { key: 'prolong', icon: <CalendarOutlined />, label: t('resellerSubscriptions.bulk.extend') },
      {
        key: 'change-server',
        icon: <CloudServerOutlined />,
        label: t('resellerSubscriptions.bulk.changeServer'),
      },
      {
        key: 'clear-server',
        icon: <ClearOutlined />,
        label: t('resellerSubscriptions.bulk.clearServer'),
      },
      { type: 'divider' },
      {
        key: 'delete-playlist',
        icon: <UnorderedListOutlined />,
        label: t('resellerSubscriptions.bulk.deletePlaylist'),
      },
      { key: 'delete-mag', icon: <UsbOutlined />, label: t('resellerSubscriptions.bulk.deleteMag') },
      {
        key: 'delete-enigma2',
        icon: <DesktopOutlined />,
        label: t('resellerSubscriptions.bulk.deleteEnigma2'),
      },
    ],
    [t],
  )

  const bulkEnabled = canEdit && selectedIds.length > 0 && !bulkBusy

  /** The name cell: owner, plan and creation date, wrapping to a second line. */
  const nameCell = (subscription: ResellerSubscription) => (
    <Space direction="vertical" size={2} style={{ lineHeight: 1.4, width: '100%' }}>
      <Space size={6} wrap>
        {/* Plain text: the reseller has no account page to open on a client, so the owner is a
            fact rather than a link. */}
        <span style={{ fontWeight: 500 }}>{subscription.username}</span>
        {subscription.status !== 'active' && (
          <Tag color={STATUS_COLOR[subscription.status]} style={{ marginInlineEnd: 0 }}>
            {t(`subscriptions.statuses.${subscription.status}`)}
          </Tag>
        )}
      </Space>
      <Space size={6} wrap style={{ fontSize: 12 }}>
        {subscription.tariffPlanId === null ? (
          <span style={{ opacity: 0.75 }}>{t('resellerSubscriptions.noPlan')}</span>
        ) : (
          // The plan name links to the reseller price list - the only plan screen this role has.
          <Typography.Link
            className="subscription-plan-link"
            onClick={() => navigate(`${area}/tariff-plans`)}
            style={{ fontSize: 12 }}
          >
            {subscription.tariffPlanName ?? t('resellerSubscriptions.noPlan')}
          </Typography.Link>
        )}
        <span style={{ opacity: 0.75 }}>·</span>
        <span style={{ opacity: 0.75 }}>
          {formatTimestamp(subscription.createdAt, language, timeZone)}
        </span>
      </Space>
    </Space>
  )

  const expiryCell = (expireAt: string | null) => {
    if (expireAt === null) {
      return <span style={{ opacity: 0.75 }}>{t('resellerSubscriptions.neverExpires')}</span>
    }

    const expired = new Date(expireAt).getTime() <= Date.now()

    return (
      <span style={{ color: expired ? '#ff4d4f' : '#52c41a' }}>
        {formatTimestamp(expireAt, language, timeZone)}
      </span>
    )
  }

  const columns: TableColumnsType<ResellerSubscription> = [
    {
      title: t('resellerSubscriptions.columns.name'),
      key: 'createdAt',
      dataIndex: 'createdAt',
      width: widths.name,
      sorter: true,
      sortDirections: SORT_DIRECTIONS,
      sortOrder: table.orderOf('createdAt'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: (_, subscription) => nameCell(subscription),
    },
    {
      title: t('resellerSubscriptions.columns.expiry'),
      dataIndex: 'expireAt',
      key: 'expireAt',
      width: widths.expiry,
      sorter: true,
      sortDirections: SORT_DIRECTIONS,
      sortOrder: table.orderOf('expireAt'),
      onHeaderCell: () => resizer('expiry'),
      render: (value: string | null) => expiryCell(value),
    },
    {
      title: t('resellerSubscriptions.columns.activeConnections'),
      dataIndex: 'activeConnectionCount',
      key: 'activeConnections',
      width: widths.activeConnections,
      align: 'center',
      onHeaderCell: () => resizer('activeConnections'),
      render: (value: number, subscription: ResellerSubscription) => {
        // Zero is a fact worth printing rather than a dash; non-zero links into the live page
        // filtered to that subscription, which is exactly the rows it counts.
        if (value === 0) {
          return (
            <span style={{ opacity: 0.75 }} aria-label={t('resellerSubscriptions.noActiveConnections')}>
              {value}
            </span>
          )
        }

        return (
          <Typography.Link
            onClick={() => navigate(`${area}/live-connections?subscriptionId=${subscription.id}`)}
          >
            {value}
          </Typography.Link>
        )
      },
    },
    {
      title: t('resellerSubscriptions.columns.connections'),
      dataIndex: 'maxConnections',
      key: 'connections',
      width: widths.connections,
      align: 'center',
      onHeaderCell: () => resizer('connections'),
      render: (value: number | null) =>
        value === null ? (
          <span style={{ opacity: 0.75 }}>{t('resellerSubscriptions.unlimited')}</span>
        ) : (
          value
        ),
    },
    {
      // Exactly the five row actions this surface has: edit, extend, show activity, download
      // playlist and reset active connections. No block-owner and no delete - they are absences,
      // not disabled buttons.
      title: t('resellerSubscriptions.columns.actions'),
      key: 'actions',
      width: widths.actions,
      onHeaderCell: () => resizer('actions'),
      render: (_, subscription) => {
        const busy = busyId === subscription.id
        const downloadAvailability = playlistDownloadAvailability(playlistTarget(subscription))
        const downloadLabel = downloadAvailability.canDownload
          ? t('subscriptions.playlistDownload.action')
          : downloadAvailability.disabledHintKey === 'noPlaylist'
            ? t('subscriptions.playlistDownload.noPlaylist')
            : t('subscriptions.playlistDownload.noCapability')

        const actions: RowAction[] = [
          {
            key: 'edit',
            label: canEdit ? t('resellerSubscriptions.actions.edit') : t('resellerSubscriptions.noPermission'),
            icon: <EditOutlined />,
            disabled: !canEdit,
            onClick: () => navigate(`${area}/subscriptions/${subscription.id}`),
          },
          {
            key: 'extend',
            label: !canEdit
              ? t('resellerSubscriptions.noPermission')
              : subscription.tariffPlanId === null
                ? t('resellerSubscriptions.prolongNeedsPlan')
                : t('resellerSubscriptions.actions.extend'),
            icon: <CalendarOutlined />,
            disabled: !canEdit || busy || subscription.tariffPlanId === null,
            onClick: () => confirmProlong(subscription),
          },
          {
            key: 'show-activity',
            label: t('resellerSubscriptions.actions.showActivity'),
            icon: <HistoryOutlined />,
            onClick: () => navigate(`${area}/connection-logs?subscriptionId=${subscription.id}`),
          },
          // Downloading is a read, so the only gate is the row's effective capability; a row
          // without a playlist id, an available family or an allowed stream format shows the
          // matching disabled hint instead of a live button the server would refuse.
          {
            key: 'download-playlist',
            label: downloadLabel,
            icon: <DownloadOutlined />,
            disabled: !downloadAvailability.canDownload,
            onClick: () => {
              if (downloadAvailability.canDownload) setPlaylistDownloadTarget(subscription)
            },
          },
          // Resetting ends every active connection of the caller's own row; the role gate is the
          // class policy and ownership is enforced by the server.
          {
            key: 'reset-connections',
            label: t('subscriptions.actions.resetConnections'),
            icon: <StopOutlined />,
            disabled: !canEdit || busy,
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

  const filtered = Boolean(table.query.search || ownerFilter || statusFilter)

  const refreshTip = `${t(autoRefresh ? 'resellerSubscriptions.pauseRefresh' : 'resellerSubscriptions.resumeRefresh')} (${t('resellerSubscriptions.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  const rowClassName = (subscription: ResellerSubscription) =>
    selectedIds.some((id) => String(id) === subscription.id) ? 'subscription-row-selected' : ''

  /** A reseller row as the shared strip component reads it: the one field it lacks is the issuer. */
  const asSubscription = (subscription: ResellerSubscription): Subscription => ({
    ...subscription,
    creatorUsername: null,
  })

  const expandable = useMemo(
    () => ({
      showExpandColumn: false,
      expandedRowKeys: (subscriptions?.items ?? []).map((row) => row.id),
      expandIcon: () => null,
      expandRowByClick: false,
      expandedRowRender: (subscription: ResellerSubscription) => (
        <SubscriptionSubrows subscription={asSubscription(subscription)} />
      ),
    }),
    [subscriptions?.items],
  )

  return (
    <SubscriptionsListContext.Provider value={listActions}>
      <Card
        className="page-card subscriptions-table"
        title={t('resellerSubscriptions.listTitle')}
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
            {hinted(
              canEdit ? t('resellerSubscriptions.bulk.menu') : t('resellerSubscriptions.noPermission'),
              <Dropdown menu={{ items: bulkItems, onClick: onBulkMenu }} disabled={!bulkEnabled}>
                <Button icon={<MoreOutlined />} loading={bulkBusy}>
                  {selectedIds.length > 0
                    ? t('resellerSubscriptions.bulk.menuWithCount', { count: selectedIds.length })
                    : t('resellerSubscriptions.bulk.menu')}
                </Button>
              </Dropdown>,
            )}
            <TableSearch
              value={table.searchText}
              onChange={table.setSearchText}
              onSearch={table.applySearch}
              labelKey="resellerSubscriptions.searchLabel"
              placeholderKey="resellerSubscriptions.searchPlaceholder"
              width={190}
            />
            <Select
              allowClear
              showSearch
              aria-label={t('resellerSubscriptions.filterAnyOwner')}
              style={{ width: 150 }}
              value={ownerFilter ?? undefined}
              options={ownerOptions}
              placeholder={t('resellerSubscriptions.filterAnyOwner')}
              optionFilterProp="label"
              onChange={chooseOwner}
            />
            <Select
              allowClear
              aria-label={t('resellerSubscriptions.filterAnyStatus')}
              style={{ width: 135 }}
              value={statusFilter ?? undefined}
              options={statusOptions}
              placeholder={t('resellerSubscriptions.filterAnyStatus')}
              onChange={chooseStatus}
            />
            <ResetColumnWidths
              label={t('resellerSubscriptions.resetWidths')}
              disabled={atDefaults}
              onClick={() => reset()}
            />
            {canEdit ? (
              <Button
                type="primary"
                icon={<PlusOutlined />}
                onClick={() => navigate(`${area}/subscriptions/add`)}
              >
                {t('resellerSubscriptions.addTitle')}
              </Button>
            ) : (
              hinted(
                t('resellerSubscriptions.noPermission'),
                <Button type="primary" icon={<PlusOutlined />} disabled>
                  {t('resellerSubscriptions.addTitle')}
                </Button>,
              )
            )}
          </Space>
        }
      >
        <ServerTable<ResellerSubscription, 'createdAt' | 'expireAt'>
          table={table}
          columns={columns}
          rows={subscriptions?.items ?? []}
          total={subscriptions?.total ?? 0}
          loading={loading}
          loadError={loadError}
          onRetry={() => void subscriptionsQuery.refetch()}
          tableWidth={tableWidth}
          emptyText={t(filtered ? 'resellerSubscriptions.noMatches' : 'resellerSubscriptions.empty')}
          showTotal={(total, [from, to]) => t('resellerSubscriptions.range', { from, to, total })}
          selection={{ selectedRowKeys: selectedIds, onChange: setSelectedIds }}
          expandable={expandable}
          rowClassName={rowClassName}
        />

        {/* The shared playlist download dialog: one instance per page, about the row clicked. */}
        <PlaylistDownloadModal
          open={playlistDownload !== null}
          target={playlistDownload}
          onClose={() => setPlaylistDownloadTarget(null)}
        />

        {/* The MAC dialog: one field, the row and the device kind it is about. A blank value
            clears the device, the same field clear a strip's delete performs. */}
        <Modal
          title={t('resellerSubscriptions.changeMacTitle')}
          open={macDialog !== null}
          okText={t('resellerSubscriptions.changeMacOk')}
          cancelText={t('actions.cancel')}
          onOk={() => void macForm.submit()}
          onCancel={closeMacDialog}
        >
          <Form form={macForm} layout="vertical" onFinish={saveMac}>
            <Form.Item
              name="mac"
              label={t('resellerSubscriptions.changeMacLabel')}
              rules={[
                {
                  validator: (_, value: string | undefined) => {
                    const trimmed = (value ?? '').trim()

                    if (trimmed.length === 0) return Promise.resolve()

                    return isMac(trimmed)
                      ? Promise.resolve()
                      : Promise.reject(new Error(t('resellerSubscriptions.changeMacInvalid')))
                  },
                },
              ]}
            >
              <Input
                value={macValue}
                onChange={(event) => setMacValue(event.target.value)}
                placeholder="AA:BB:CC:DD:EE:FF"
                maxLength={17}
              />
            </Form.Item>
          </Form>
        </Modal>

        {/* The bulk server pin: one picker over the reseller server list, and the `change-server`
            action carrying the chosen identifier. */}
        <Modal
          title={t('resellerSubscriptions.bulk.changeServerTitle')}
          open={bulkDialog === 'server'}
          okText={t('resellerSubscriptions.bulk.apply')}
          okButtonProps={{ disabled: !bulkServerId, loading: bulkBusy }}
          cancelText={t('actions.cancel')}
          onOk={() =>
            runBulk({ action: 'change-server', serverId: bulkServerId ?? undefined }, closeBulkDialog)
          }
          onCancel={closeBulkDialog}
        >
          <Select
            allowClear
            showSearch
            aria-label={t('resellerSubscriptions.bulk.changeServerPlaceholder')}
            style={{ width: '100%' }}
            value={bulkServerId ?? undefined}
            options={serverOptions}
            placeholder={t('resellerSubscriptions.bulk.changeServerPlaceholder')}
            optionFilterProp="label"
            onChange={(value) => setBulkServerId(value ?? null)}
          />
          <p style={{ margin: '12px 0 0' }}>{t('resellerSubscriptions.bulk.changeServerHint')}</p>
        </Modal>
      </Card>
    </SubscriptionsListContext.Provider>
  )
}
