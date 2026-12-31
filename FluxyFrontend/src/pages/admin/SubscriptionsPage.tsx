import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import {
  App,
  Button,
  Card,
  Dropdown,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Tag,
  Typography,
} from 'antd'
import type { MenuProps, TableColumnsType } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import {
  CalendarOutlined,
  ClearOutlined,
  CloudServerOutlined,
  DeleteOutlined,
  DesktopOutlined,
  DownloadOutlined,
  EditOutlined,
  HistoryOutlined,
  MoreOutlined,
  PauseCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  StopOutlined,
  TagOutlined,
  UnorderedListOutlined,
  UsbOutlined,
  UserSwitchOutlined,
} from '@ant-design/icons'
import { SUBSCRIPTIONS_PAGE_SIZE } from '../../features/subscriptions/api'
import { isMac, replacesPlaylistId } from '../../features/subscriptions/subscriptionRules'
import { projectedExpiry } from '../../features/subscriptions/prolongPreview'
import type { BulkSubscriptionAction, SubscriptionSortField } from '../../features/subscriptions/api'
import SubscriptionSubrows from '../../features/subscriptions/components/SubscriptionSubrows'
import PlaylistDownloadModal from '../../features/subscriptions/components/PlaylistDownloadModal'
import { playlistDownloadAvailability } from '../../features/subscriptions/playlistDownload'
import type { PlaylistDownloadTarget } from '../../features/subscriptions/playlistDownload'
import type {
  SubscriptionMacKind,
  SubscriptionsListActions,
} from '../../features/subscriptions/components/SubscriptionsListContext'
import { SubscriptionsListContext } from '../../features/subscriptions/components/SubscriptionsListContext'
import type { Subscription, SubscriptionStatus } from '../../features/subscriptions/types'
import { SUBSCRIPTION_STATUSES } from '../../features/subscriptions/subscriptionOptions'
import { useProfile } from '../../features/profile/hooks/queries'
import { useAllUsers } from '../../features/users/hooks/queries'
import {
  useBulkSubscriptions,
  useDeleteSubscription,
  useGeneratePlaylistId,
  usePatchSubscription,
  useProlongSubscription,
  useResetSubscriptionConnections,
} from '../../features/subscriptions/hooks/mutations'
import { useSubscriptions } from '../../features/subscriptions/hooks/queries'
import { useTariffPlans } from '../../features/tariff-plans/hooks/queries'
import { useAllServers } from '../../features/servers/hooks/queries'
import { useVideoStreams } from '../../features/video-streams/hooks/queries'
import SendEventModal from '../../features/mag-events/components/SendEventModal'
import { hinted } from '../../utils/hinted'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { tableResults } from '../../utils/tableResults'
import { dashedCell } from '../../utils/tableCells'
import { enumParam, withFilter } from '../../utils/tableParams'
import { actionsColumnWidth } from '../../utils/tableWidths'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../components/table'
import { useBulkAction, useColumnWidths, useRowAction, useServerTable } from '../../hooks/table'
import { formatTimestamp } from '../../utils/dateFormat'
import { SORT_DIRECTIONS } from '../../utils/tableSort'
import { ApiError, messageForError, successTextFor, textForCode } from '../../utils/http'

/** How often the table re-reads itself while the toggle below is on, in milliseconds. */
const AUTO_REFRESH_MS = 30_000

/**
 * The directions a sortable header walks.
 *
 * **Three entries ending in `ascend`, not antd's default pair.** `ServerTable` now sets this
 * cycle as the frame's own default, and this file imports it rather than writing a second copy:
 * one rule, one place to fix. The reason it cannot be antd's pair is written on the constant.
 */

/** The six columns, in the order they are drawn. */
type SubscriptionColumnKey =
  | 'name'
  | 'expiry'
  | 'activeConnections'
  | 'connections'
  | 'creator'
  | 'actions'

const COLUMN_KEYS: readonly SubscriptionColumnKey[] = [
  'name',
  'expiry',
  'activeConnections',
  'connections',
  'creator',
  'actions',
]

/**
 * The width each column starts at, summing to **1190**; the selection column takes them to the
 * same **1230** the other administrator tables reach.
 *
 * The name column takes everything the others leave, because it is the two-line cell the whole
 * table is read by - owner, plan, creation date and the status tag - and it is the only one that
 * truncates no second time. The actions column is exactly as wide as the buttons a row draws
 * (`actionsColumnWidth`); see below for why its count is six.
 *
 * **`activeConnections` and `connections` are the same width**, on the owner's correction: the
 * two are read as one thought ("3 of 5"), they hold the same kind of value - one small integer -
 * and a pair of columns that differ by fourteen pixels makes a sentence out of two numbers that
 * are meant to be one. One number, `CONNECTIONS_COLUMN_WIDTH`, feeds both, so they cannot drift.
 *
 * `activeConnections` was carved out of the name column rather than added beside the table: the
 * owner asked for it before the ceiling, and the total may not grow.
 */
const CONNECTIONS_COLUMN_WIDTH = 134

const FIXED_COLUMN_WIDTHS = {
  expiry: 170,
  // Was 150 before the "Продлить" action arrived. The actions column grew by the fifth button and
  // this column gave the room back, so the table keeps its 1190 total.
  connections: CONNECTIONS_COLUMN_WIDTH,
  // The count beside it, at exactly the same width - see above.
  activeConnections: CONNECTIONS_COLUMN_WIDTH,
  creator: 180,
}

/**
 * The actions column is exactly as wide as the buttons a row draws.
 *
 * **Seven**: the button count is the formula's whole input, and the earlier six counted edit,
 * prolong, show-activity, kill, block-owner and delete; the «Download playlist» read joined
 * after show-activity. The extra button's width comes out of the name column by construction
 * (it is the table's remainder, and it is the column that truncates into a tooltip), so the
 * table keeps its 1190 total.
 */
const ACTIONS_WIDTH = actionsColumnWidth(7)
const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<SubscriptionColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.subscriptions.columnWidths'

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

/**
 * The row the send-event dialog is about.
 *
 * The same two facts `SendEventModal` names - the identifier it posts and the name it prints -
 * kept here because whether the dialog is open is this page's state. Structural rather than
 * imported, because a feature exports no component prop types through a barrel.
 */
interface SendEventTarget {
  id: string
  title: string
}

/** The three dialogs a bulk run needs a value for. */
type BulkDialog = 'tariff' | 'creator' | 'server'

interface SubscriptionsPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/** The structural playlist download target of one admin row (plan presence from its plan id). */
const playlistTarget = (subscription: Subscription): PlaylistDownloadTarget => ({
  playlistId: subscription.playlistId,
  enigma2Mac: subscription.enigma2Mac,
  hasPlan: subscription.tariffPlanId !== null,
  supportsPlaylist: subscription.supportsPlaylist,
  supportsEnigma2: subscription.supportsEnigma2,
  supportsMag: subscription.supportsMag,
  outputFormats: subscription.outputFormats,
})

/**
 * The admin's subscriptions table - the page behind `nav.items.subscriptionsManage`.
 *
 * Shaped after `VideoStreamsPage` down to the same pieces, because two tables on one page of one
 * application having different rules for a resize handle, a pager, a sort arrow or an auto-refresh
 * toggle would be two places for one of those rules to be quietly wrong.
 *
 * **Paging, searching, filtering and sorting are server side**, for the reason every other table's
 * are: `total`. The status is *computed* by the server, so a filter here would be an answer the
 * browser could not reproduce - the tag and the filter must come from the same rule.
 *
 * **The service subrows are forced-open expanded rows.** Every row is expanded, there is no
 * chevron and no interaction: the strips below a row are part of it rather than something hidden
 * behind a disclosure, which is what the owner asked for.
 *
 * The **auto-refresh** re-reads every 30 seconds, on by default, through the same icon-only button
 * the streams page draws.
 */
export default function SubscriptionsPage(_props: SubscriptionsPageProps) {
  const { t, i18n } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()

  const table = useServerTable<Subscription, SubscriptionSortField>({
    defaultSort: { by: 'createdAt', order: 'desc' },
    sortFields: ['createdAt', 'expireAt'],
    pageSize: SUBSCRIPTIONS_PAGE_SIZE,
  })

  /**
   * The three filters, in the address rather than in this component's state - the decision every
   * server-paged table makes about what it is showing: the address is the single source, so it is
   * shareable and a reload keeps the filter.
   */
  const [searchParams, setSearchParams] = useSearchParams()
  const ownerFilter = searchParams.get('ownerId') || null
  const creatorFilter = searchParams.get('creatorId') || null
  const statusFilter = enumParam<SubscriptionStatus>(searchParams, 'status', SUBSCRIPTION_STATUSES)

  /** Whether the table re-reads itself. On by default, and pausing is one press. */
  const [autoRefresh, setAutoRefresh] = useState(true)

  const subscriptionsQuery = useSubscriptions({
    ...table.query,
    ownerId: ownerFilter,
    creatorId: creatorFilter,
    status: statusFilter,
  })
  const { data: subscriptions, loadError, loading } = tableResults(subscriptionsQuery)

  // The filters' option lists, each in a query of its own so a failure of one is a failure of one.
  const profileQuery = useProfile()
  const granted = profileQuery.data?.permissions ?? []
  const canEdit = granted.includes('editSubscriptions')

  const usersQuery = useAllUsers()
  const users = usersQuery.data?.items ?? []

  const plansQuery = useTariffPlans({
    page: 1,
    pageSize: 1000,
    search: '',
    sortBy: 'name',
    sortOrder: 'asc',
  })
  const plans = plansQuery.data?.items ?? []

  /**
   * The servers the bulk "set preferred server" dialog offers.
   *
   * The same read the form makes, and for the same reason: it is gated by the subscription view
   * grant, so a page an operator may open can always fill the picker. A failure leaves the dialog
   * with an empty list rather than failing the table.
   */
  const serversQuery = useAllServers()

  /**
   * The streams a `playChannel` event may open, read at the page level - the connection log's
   * and the stream problem log's precedent, and the reason the dialog takes its options rather
   * than fetching them: a feature imports neither another feature nor a page. The read is
   * deduplicated by the query client, so the subscriptions table and every other screen that
   * lists streams share one answer, and a failure here offers an empty picker rather than
   * failing the table.
   */
  const streamsQuery = useVideoStreams({
    page: 1,
    pageSize: 1000,
    search: '',
    sortBy: 'name',
    sortOrder: 'asc',
  })
  const channelOptions = (streamsQuery.data?.items ?? []).map((stream) => ({
    value: stream.id,
    label: stream.name,
  }))

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<SubscriptionColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''
  const timeZone = profileQuery.data?.timeZone ?? null
  const language = i18n.resolvedLanguage ?? i18n.language

  // The writes a row performs, and the generator the playlist strip uses.
  const removeSubscription = useDeleteSubscription()
  const patchField = usePatchSubscription()
  const generatePlaylistId = useGeneratePlaylistId()
  const bulk = useBulkSubscriptions()

  const prolong = useProlongSubscription()
  const resetConnections = useResetSubscriptionConnections()

  const { busyId, runAction, confirmDelete: askDelete } = useRowAction<Subscription>({
    refetch: () => void subscriptionsQuery.refetch(),
    rows: subscriptions?.items,
    page: table.page,
    setPage: table.setPage,
  })

  const { selectedIds, setSelectedIds, bulkBusy, applyBulk } = useBulkAction({
    rows: subscriptions?.items,
    refetch: () => void subscriptionsQuery.refetch(),
    partialTitleKey: 'subscriptions.bulk.partialTitle',
  })

  /** The MAC dialog and the two bulk value dialogs. */
  const [macForm] = Form.useForm<{ mac: string }>()
  const [macDialog, setMacDialog] = useState<MacDialogState | null>(null)
  const [macValue, setMacValue] = useState('')
  const [bulkDialog, setBulkDialog] = useState<BulkDialog | null>(null)
  const [bulkTariffId, setBulkTariffId] = useState<string | null>(null)
  const [bulkCreatorId, setBulkCreatorId] = useState<string | null>(null)
  const [bulkServerId, setBulkServerId] = useState<string | null>(null)

  /**
   * The send-event dialog, and the one row it is about.
   *
   * The modal itself lives in `features/mag-events/components/SendEventModal` - the dialog is
   * the journal's to draw - while *whether* it is open, and the row it names, is this page's
   * state, exactly like `macDialog`. That split is what keeps the streams list it needs (a
   * page-level cross-domain read) out of the feature.
   */
  const [sendEventTarget, setSendEventTarget] = useState<SendEventTarget | null>(null)

  /**
   * The «Download playlist» dialog and the row it is about. The target is memoized from the row
   * so the modal's reset effect sees one stable object while the dialog stays open and only
   * re-seeds the defaults when it opens for a different row.
   */
  const [playlistDownloadTarget, setPlaylistDownloadTarget] = useState<Subscription | null>(null)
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
    setBulkTariffId(null)
    setBulkCreatorId(null)
    setBulkServerId(null)
  }

  /**
   * The timer that keeps the table honest about a fact the server computes from the clock.
   *
   * The ref rather than the query in the dependency array is the whole point: `refetch` is a new
   * function whenever the answer changes, so naming it here would restart the interval after every
   * re-read. The ref is written on every render and read on every tick, so the interval is created
   * once per change of the toggle and always calls the newest fetch.
   */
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

  const chooseCreator = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'creatorId', value), { replace: true })

  const chooseStatus = (value: SubscriptionStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const resizer = (key: SubscriptionColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('subscriptions.resizeColumn', { column: t(`subscriptions.columns.${key}`) }))

  const confirmDelete = (subscription: Subscription) =>
    askDelete(subscription, {
      name: subscription.username,
      titleKey: 'subscriptions.deleteConfirmTitle',
      bodyKey: 'subscriptions.deleteConfirmBody',
      okKey: 'subscriptions.deleteConfirmOk',
      run: () => removeSubscription.mutateAsync({ id: subscription.id }),
    })

  /**
   * Resets every active connection of one subscription after asking, naming the row and stating
   * that all live connections are ended and any in-flight stream is cancelled.
   */
  const confirmResetConnections = (subscription: Subscription) =>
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
   * Blocks the owner of one row through the account block, reusing the same endpoint the accounts
   * screen posts to so the sessions are revoked and an already-blocked owner is a success.
   */
  const blockOwner = (subscription: Subscription) =>
    modal.confirm({
      title: t('subscriptions.blockOwnerConfirmTitle'),
      content: t('subscriptions.blockOwnerConfirmBody', { name: subscription.username }),
      okText: t('subscriptions.blockOwnerConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: async () => {
        // The single-row block goes through the bulk endpoint because that is the one the
        // account block is exposed on; its per-row answer is the report, so this reads it the
        // same way the bulk run does rather than through `useRowAction`, whose result type is
        // one message.
        try {
          const result = await bulk.mutateAsync({
            payload: { action: 'block-owner', ids: [subscription.id] },
          })

          const item = result.items[0]

          if (item?.ok) message.success(successTextFor(result))
          else message.error(item ? textForCode(item.code) ?? item.message : messageForError(null))

          void subscriptionsQuery.refetch()
        } catch (error) {
          message.error(messageForError(error))
        }
      },
    })

  /**
   * Mints a playlist id and stores it on one subscription.
   *
   * The mint is its own request and the store is a field patch, because the two are different
   * things: the generator writes nothing, and the patch changes one field without touching the
   * ones a row strip never saw.
   *
   * **Replacing an existing id asks first; the first generation does not.** A row that already
   * holds a playlist loses something the moment the patch lands - the old id stops resolving and
   * every device still configured with it loses access - so the operator is told which id goes
   * before it goes. The add line only ever appears on a row with no playlist, so that path is
   * untouched by the question. The rule itself is `replacesPlaylistId` in `subscriptionRules`,
   * unit-tested there; the branch below is only its call site.
   */
  const mintPlaylist = (subscription: Subscription) => {
    const currentPlaylistId = subscription.playlistId

    const run = async () => {
      try {
        const answer = await generatePlaylistId.mutateAsync({})

        await patchField.mutateAsync({
          id: subscription.id,
          patch: { playlistId: answer.playlistId },
        })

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
      title: t('subscriptions.playlistRegenerateConfirmTitle'),
      content: t('subscriptions.playlistRegenerateConfirmBody', {
        playlistId: currentPlaylistId,
      }),
      okText: t('subscriptions.playlistRegenerateConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: run,
    })
  }

  /**
   * The last-service refusal, as a plain sentence.
   *
   * A subrow action is a click on **one** row, so the bulk "changed N of M, the rest were refused"
   * summary is the wrong sentence for it (design decision 16). The server refuses this case with
   * `validation_failed` naming the service fields, and the honest client answer is a message that
   * says what happened rather than a report about a selection that was never made.
   */
  const refuseLastService = () =>
    void message.error({
      content: t('subscriptions.lastServiceBody'),
      key: 'subscription-last-service',
    })

  /** Whether a refusal from a strip is the last-service one. */
  const isLastServiceRefusal = (error: unknown): boolean =>
    error instanceof ApiError &&
    error.errors !== null &&
    ['playlistId', 'magMac', 'enigma2Mac'].some((field) => field in error.errors!)

  /**
   * The actions one row's service strips perform. Built once per render into a value the context
   * hands down, since `expandedRowRender` is a function of the row alone and has no prop path of
   * its own. Every one of them is the single-field patch, and every refusal is reported with
   * single-row wording.
   */
  const listActions: SubscriptionsListActions = {
    canEdit,
    copy: (value) => {
      void navigator.clipboard?.writeText(value)
      void message.success(t('subscriptions.services.copied'))
    },
    regenerate: (subscription) => mintPlaylist(subscription),
    addPlaylist: (subscription) => mintPlaylist(subscription),
    changeMac: (subscription, kind) => {
      const current = kind === 'mag' ? (subscription.magMac ?? '') : (subscription.enigma2Mac ?? '')

      setMacDialog({ subscription, kind })
      setMacValue(current)
      macForm.setFieldsValue({ mac: current })
    },
    // The journal is the page behind `admin/mag-events`; the drill-down is the same link the
    // "Show activity" action draws, so it is built from the area rather than a copied segment.
    magEvents: (subscription) =>
      navigate(`${area}/mag-events?subscriptionId=${subscription.id}`),
    // Sending is a dialog, and which row it is about is this page's state - exactly like
    // `macDialog` above. A row with no device cannot be sent to: the subrow only draws the
    // button for a MAG subscription, so this is the defence for a list that went stale between
    // the read and the click, and it names the same fact the server answers with
    // `mag_device_missing`.
    sendEvent: (subscription) => {
      if (subscription.magMac === null) {
        void message.error(t('subscriptions.sendEvent.needsMagMac'))
        return
      }

      setSendEventTarget({ id: subscription.id, title: subscription.username })
    },
    // An empty string is "clear" on this API, which is what makes one request express both the
    // removal and the change of a field. A refusal is reported here rather than by
    // `useRowAction`, because the last-service case has its own sentence.
    clearPlaylist: (subscription) =>
      clearField(subscription, { playlistId: '' }),
    clearMag: (subscription) =>
      clearField(subscription, { magMac: '' }),
    clearEnigma2: (subscription) =>
      clearField(subscription, { enigma2Mac: '' }),
  }

  /**
   * Clears one service field and reports the outcome in single-row words.
   *
   * `useRowAction` is deliberately not used here: its error path is a toast carrying the server's
   * sentence, and the last-service refusal is better said as "the last service cannot be removed"
   * than as a field-name validation message. A success is a toast from the answer's code, which is
   * the same wording the addressed endpoint gives.
   */
  const clearField = async (
    subscription: Subscription,
    patch: { playlistId?: string; magMac?: string; enigma2Mac?: string },
  ) => {
    try {
      const answer = await patchField.mutateAsync({ id: subscription.id, patch })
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

  const saveMac = () => {
    if (!macDialog) return

    const value = (macForm.getFieldValue('mac') as string | undefined ?? macValue).trim()

    // A blank clears the device, which is the same field clear the strip's delete action performs.
    void runAction(
      () =>
        patchField.mutateAsync({
          id: macDialog.subscription.id,
          patch:
            macDialog.kind === 'mag' ? { magMac: value } : { enigma2Mac: value },
        }),
      macDialog.subscription,
    )

    closeMacDialog()
  }

  /**
   * Runs one operation over the selection: the ids, the reporting, the re-read and the clearance
   * are `useBulkAction`'s, and the request itself is `useBulkSubscriptions`'s.
   */
  const runBulk = (
    payload: Omit<Parameters<typeof bulk.mutateAsync>[0]['payload'], 'ids'>,
    onSettled?: () => void,
  ) =>
    applyBulk(
      () => bulk.mutateAsync({ payload: { ...payload, ids: selectedIds.map(String) } }),
      onSettled,
    )

  /** Asks before deleting a selection, the one bulk operation that cannot be undone. */
  const confirmBulkDelete = () => {
    modal.confirm({
      title: t('subscriptions.bulk.deleteTitle', { count: selectedIds.length }),
      content: t('subscriptions.bulk.deleteBody'),
      okText: t('subscriptions.deleteConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'delete' }),
    })
  }

  /** Asks before blocking a selection, which ends sessions on every account in it. */
  const confirmBulkBlock = () => {
    modal.confirm({
      title: t('subscriptions.bulk.blockOwnerTitle', { count: selectedIds.length }),
      content: t('subscriptions.bulk.blockOwnerBody'),
      okText: t('subscriptions.blockOwnerConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'block-owner' }),
    })
  }

  /**
   * Asks before clearing the preferred server of a selection, the confirm-only half of the pair.
   *
   * It is a question rather than a menu entry that fires, because it is the one bulk operation
   * whose whole content is a removal: an operator who clicked the wrong line would otherwise
   * unpin a page of subscriptions with nothing to undo.
   */
  const confirmBulkClearServer = () => {
    modal.confirm({
      title: t('subscriptions.bulk.clearServerTitle', { count: selectedIds.length }),
      content: t('subscriptions.bulk.clearServerBody'),
      okText: t('subscriptions.bulk.clearServerOk'),
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'clear-server' }),
    })
  }

  /**
   * Asks before prolonging one row, naming the date it will move to.
   *
   * A prolongation moves a date that may already have been extended on purpose, and clicking again
   * does not undo it - the delete-confirm pattern of this page, for the same reason. But "extend
   * this subscription?" repeats the verb the operator just pressed; the fact they cannot see is
   * *which date* it becomes, so the question states it.
   *
   * The date is `projectedExpiry`'s: `max(now, the stored expiry) + the plan's duration`, the same
   * rule `SubscriptionRules.ProlongedExpiry` applies on the server, printed through
   * `formatTimestamp` in this account's zone and this page's language - exactly as the expiry cell
   * behind the dialog prints it.
   *
   * How close the preview lands depends on which side of `max` the row is on, and the two cases are
   * not equally exact:
   *
   * - An **active** row previews *exactly*. Its floor is the stored expiry - a value the page and
   *   the server both already hold - so the only input either side computes with is the plan's
   *   duration, and both add it to the same instant.
   * - An **expired** row previews from the moment this dialog computed `now`. The server's floor is
   *   *its* request-time now, which is a few moments later, so the stored value lands later than
   *   the promise by however long the operator leaves the dialog open. That dwell is unbounded, and
   *   it is visible: the formatter prints seconds.
   *
   * The row's button is disabled without a plan (`prolongNeedsPlan`), so a projection here is
   * always available; the null branch is the belt to that braces and asks without a date rather
   * than pretending to have one.
   */
  const confirmProlong = (subscription: Subscription) => {
    const projected = projectedExpiry(subscription, dayjs())

    modal.confirm({
      title: t('subscriptions.prolongConfirmTitle'),
      content: projected
        ? t('subscriptions.prolongConfirmBody', {
            name: subscription.username,
            expiry: formatTimestamp(projected.toISOString(), language, timeZone),
            plan: subscription.tariffPlanName ?? t('subscriptions.noPlan'),
          })
        : // Its own sentence, not the title again: a dialog whose body repeats its heading tells
          // the operator nothing, and this line is the only place that can say *why* there is no
          // date to show.
          t('subscriptions.prolongNoDateBody', { name: subscription.username }),
      okText: t('subscriptions.prolongConfirmOk'),
      cancelText: t('actions.cancel'),
      onOk: () => runAction(() => prolong.mutateAsync({ id: subscription.id }), subscription),
    })
  }

  /**
   * The same question over a selection.
   *
   * No date here, and that is the honest answer: each row is extended by its own plan's duration
   * from its own expiry, so a selection of two rows has two answers. The sentence names the rule
   * instead, which is the whole of what can be said about a set.
   */
  const confirmBulkProlong = () => {
    modal.confirm({
      title: t('subscriptions.bulk.prolongTitle', { count: selectedIds.length }),
      content: t('subscriptions.bulk.prolongBody'),
      okText: t('subscriptions.prolongConfirmOk'),
      cancelText: t('actions.cancel'),
      onOk: () => runBulk({ action: 'prolong' }),
    })
  }

  const onBulkMenu: MenuProps['onClick'] = ({ key }) => {
    switch (key as BulkSubscriptionAction) {
      case 'change-tariff':
        setBulkDialog('tariff')
        break
      case 'change-creator':
        setBulkDialog('creator')
        break
      case 'change-server':
        setBulkDialog('server')
        break
      case 'clear-server':
        confirmBulkClearServer()
        break
      case 'delete':
        confirmBulkDelete()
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
      case 'prolong':
        confirmBulkProlong()
        break
      case 'block-owner':
        confirmBulkBlock()
        break
    }
  }

  /** The ten entries, in the order the menu draws them. */
  const bulkItems = useMemo<MenuProps['items']>(
    () => [
      { key: 'change-tariff', icon: <TagOutlined />, label: t('subscriptions.bulk.changeTariff') },
      {
        key: 'change-creator',
        icon: <UserSwitchOutlined />,
        label: t('subscriptions.bulk.changeCreator'),
      },
      { key: 'prolong', icon: <CalendarOutlined />, label: t('subscriptions.bulk.extend') },
      {
        key: 'change-server',
        icon: <CloudServerOutlined />,
        label: t('subscriptions.bulk.changeServer'),
      },
      {
        key: 'clear-server',
        icon: <ClearOutlined />,
        label: t('subscriptions.bulk.clearServer'),
      },
      { type: 'divider' },
      {
        key: 'delete-playlist',
        icon: <UnorderedListOutlined />,
        label: t('subscriptions.bulk.deletePlaylist'),
      },
      // The two device clears take the icons the sidebar's device entries used before those
      // entries were folded into this list: a MAG box is a USB stick to this application and an
      // Enigma2 receiver is a desktop machine. What they replaced said nothing about a device - a
      // swap arrow reads as "move" and a clock reads as "schedule", which is the prolongation
      // sitting three items above - and neither was distinguishable from the delete below it at a
      // glance. `UsbOutlined`/`DesktopOutlined` are also different shapes from each other and from
      // the trash can, which is the property the owner asked for.
      { key: 'delete-mag', icon: <UsbOutlined />, label: t('subscriptions.bulk.deleteMag') },
      {
        key: 'delete-enigma2',
        icon: <DesktopOutlined />,
        label: t('subscriptions.bulk.deleteEnigma2'),
      },
      { type: 'divider' },
      { key: 'block-owner', icon: <StopOutlined />, label: t('subscriptions.bulk.blockOwner') },
      {
        key: 'delete',
        icon: <DeleteOutlined />,
        danger: true,
        label: t('subscriptions.bulk.delete'),
      },
    ],
    [t],
  )

  const bulkEnabled = canEdit && selectedIds.length > 0 && !bulkBusy

  /**
   * The name cell: owner, plan, creation date and one status tag, wrapping to a second line.
   *
   * Four facts in one cell rather than four columns, because they answer one question together -
   * whose subscription this is, what it is sold under, when it was issued and whether it works -
   * and a reader scanning the table reads them as one block.
   */
  const nameCell = (subscription: Subscription) => (
    <Space direction="vertical" size={2} style={{ lineHeight: 1.4, width: '100%' }}>
      <Space size={6} wrap>
        {/* The owner and the plan are links to the screens that own them: an operator looking at
            a row is one click from the account and the price list rather than from a search. Both
            are `extra` routes with no menu item of their own, which is exactly what a link is for. */}
        <Typography.Link
          onClick={() => navigate(`${area}/users/${subscription.userId}`)}
          style={{ fontWeight: 500 }}
        >
          {subscription.username}
        </Typography.Link>
        {subscription.status !== 'active' && (
          <Tag color={STATUS_COLOR[subscription.status]} style={{ marginInlineEnd: 0 }}>
            {t(`subscriptions.statuses.${subscription.status}`)}
          </Tag>
        )}
      </Space>
      {/* The second line is quieter than the first - a plan and a date are reference, the owner
          is the subject - but `opacity` on this whole line was too blunt for it: the plan is a
          *link*, and the line's 0.75 multiplied with the link's own 0.9 left it at 67% of its
          colour. In dark mode that measured 2.8:1 against the row, 2.1:1 on a selected one. The
          dimming now lives on the plain spans, so the date still recedes while the link carries a
          colour chosen for the surface behind it (see `.subscription-plan-link` in `index.css`). */}
      <Space size={6} wrap style={{ fontSize: 12 }}>
        {subscription.tariffPlanId === null ? (
          <span style={{ opacity: 0.75 }}>{t('subscriptions.noPlan')}</span>
        ) : (
          <Typography.Link
            className="subscription-plan-link"
            onClick={() => navigate(`${area}/tariff-plans/${subscription.tariffPlanId}`)}
            style={{ fontSize: 12 }}
          >
            {subscription.tariffPlanName ?? t('subscriptions.noPlan')}
          </Typography.Link>
        )}
        <span style={{ opacity: 0.75 }}>·</span>
        <span style={{ opacity: 0.75 }}>
          {formatTimestamp(subscription.createdAt, language, timeZone)}
        </span>
      </Space>
    </Space>
  )

  /**
   * The expiry cell: "never" for a null expiry, red for one in the past and green otherwise.
   *
   * The colour is a description of the fact rather than a rank: an expired subscription reads red
   * because it does not work, not because red means "worse than yellow".
   */
  const expiryCell = (expireAt: string | null) => {
    if (expireAt === null) {
      return <span style={{ opacity: 0.75 }}>{t('subscriptions.neverExpires')}</span>
    }

    const expired = new Date(expireAt).getTime() <= Date.now()

    return (
      <span style={{ color: expired ? '#ff4d4f' : '#52c41a' }}>
        {formatTimestamp(expireAt, language, timeZone)}
      </span>
    )
  }

  const columns: TableColumnsType<Subscription> = [
    {
      // The two-line cell the whole table is read by, and the one that carries the creation date -
      // so its header is what controls the `createdAt` order. The default order is `createdAt`
      // desc; without this header no control reached it at all (design decision 17).
      title: t('subscriptions.columns.name'),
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
      // The key **is** the server's sort field, exactly as the name column's `createdAt` is. antd
      // hands a sorter's `columnKey` over as `sortBy`, and `useServerTable` judges it against
      // `['createdAt', 'expireAt']` - so `key: 'expiry'` was rejected and the request silently
      // fell back to `createdAt` while the arrow never lit. `dataIndex` stays the data path.
      title: t('subscriptions.columns.expiry'),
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
      // The count of connections running now, from the server's grouped query. It sits before the
      // ceiling the row was already showing: the two are read as one thought ("3 of 5"), and this
      // is the fact that changes while the page is open - which is why the auto-refresh above
      // re-reads the list.
      //
      // **It is the row's one count that is also a link.** An operator who sees "3" wants the
      // three rows, and the live table is exactly those rows; sending them there with the filter
      // already in the address is the difference between a number and a question answered. It is
      // a read, so it is not gated on `editSubscriptions` - the same rule the "Show activity"
      // action follows - and it points at the **live** page rather than the activity one, because
      // `activeConnectionCount` counts open sessions (`ended_at IS NULL`), which is what the live
      // mode lists.
      title: t('subscriptions.columns.activeConnections'),
      dataIndex: 'activeConnectionCount',
      key: 'activeConnections',
      width: widths.activeConnections,
      align: 'center',
      onHeaderCell: () => resizer('activeConnections'),
      render: (value: number, subscription: Subscription) => {
        // Zero is a fact worth printing rather than a dash: it means "none are running", which is
        // different from "the server did not say". It is also deliberately **not** a link: a
        // link to a filtered list that says "no matches" is a control whose only outcome is an
        // empty table, and there is nothing behind it to go and read.
        if (value === 0) {
          return (
            <span style={{ opacity: 0.75 }} aria-label={t('subscriptions.noActiveConnections')}>
              {value}
            </span>
          )
        }

        return (
          <Typography.Link
            onClick={() =>
              navigate(`${area}/live-connections?subscriptionId=${subscription.id}`)
            }
          >
            {value}
          </Typography.Link>
        )
      },
    },
    {
      title: t('subscriptions.columns.connections'),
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
      title: t('subscriptions.columns.creator'),
      dataIndex: 'creatorUsername',
      key: 'creator',
      width: widths.creator,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('creator'),
      render: (value: string | null) => dashedCell(value),
    },
    {
      // Edit, prolong, show-activity, download-playlist, reset-connections, block-owner and delete.
      title: t('subscriptions.columns.actions'),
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
            label: canEdit ? t('subscriptions.actions.edit') : t('subscriptions.noPermission'),
            icon: <EditOutlined />,
            disabled: !canEdit,
            onClick: () => navigate(`${area}/subscriptions/${subscription.id}`),
          },
          // Prolongation needs a plan to take its length from, so a plan-less row draws the
          // button disabled with the reason - the server refuses the same request with a
          // validation error naming the plan field.
          {
            key: 'prolong',
            label: !canEdit
              ? t('subscriptions.noPermission')
              : subscription.tariffPlanId === null
                ? t('subscriptions.prolongNeedsPlan')
                : t('subscriptions.actions.extend'),
            icon: <CalendarOutlined />,
            disabled: !canEdit || busy || subscription.tariffPlanId === null,
            onClick: () => confirmProlong(subscription),
          },
          // Reading what a subscription has been used for is a read, so it is not gated on
          // `editSubscriptions`: an operator who may only view the list may see the log of it.
          // It sits before the kill stub because it is the action that works, and a working
          // control should not come after one that cannot.
          {
            key: 'show-activity',
            label: t('subscriptions.actions.showActivity'),
            icon: <HistoryOutlined />,
            onClick: () => navigate(`${area}/connection-logs?subscriptionId=${subscription.id}`),
          },
          // Downloading is a public read of the playlist, so it is not gated on
          // `editSubscriptions`: an operator who may only view the list may download. The row's
          // effective capability is the whole gate: without a playlist id, an available family or
          // an allowed stream format the action is disabled with the matching hint instead of
          // opening a live button that the server would refuse.
          {
            key: 'download-playlist',
            label: downloadLabel,
            icon: <DownloadOutlined />,
            disabled: !downloadAvailability.canDownload,
            onClick: () => {
              if (downloadAvailability.canDownload) setPlaylistDownloadTarget(subscription)
            },
          },
          // Resetting ends every active connection of the subscription and cancels in-flight
          // relays. It changes what the subscription surface holds, so an operator without
          // `editSubscriptions` sees it disabled with the permission sentence as its hint.
          {
            key: 'reset-connections',
            label: canEdit
              ? t('subscriptions.actions.resetConnections')
              : t('subscriptions.noPermission'),
            icon: <StopOutlined />,
            disabled: !canEdit || busy,
            onClick: () => confirmResetConnections(subscription),
          },
          {
            key: 'block-owner',
            label: canEdit
              ? t('subscriptions.actions.blockOwner')
              : t('subscriptions.noPermission'),
            icon: <UserSwitchOutlined />,
            danger: true,
            disabled: !canEdit || busy,
            onClick: () => blockOwner(subscription),
          },
          {
            key: 'delete',
            label: canEdit ? t('subscriptions.actions.delete') : t('subscriptions.noPermission'),
            icon: <DeleteOutlined />,
            danger: true,
            disabled: !canEdit || busy,
            onClick: () => confirmDelete(subscription),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  const ownerOptions = useMemo(
    () => users.map((user) => ({ value: user.id, label: user.username })),
    [users],
  )

  // The issuers: users whose role is an administrator or a reseller, which is the rule the server
  // enforces. Offering a client here would be a menu whose every entry is refused.
  const creatorOptions = useMemo(
    () =>
      users
        .filter((user) => user.role === 'Admin' || user.role === 'Reseller')
        .map((user) => ({ value: user.id, label: user.username })),
    [users],
  )

  const planOptions = useMemo(
    () => plans.map((plan) => ({ value: plan.id, label: plan.name })),
    [plans],
  )

  const serverOptions = useMemo(
    () => (serversQuery.data ?? []).map((server) => ({ value: server.id, label: server.name })),
    [serversQuery.data],
  )

  const statusOptions = useMemo(
    () =>
      SUBSCRIPTION_STATUSES.map((status) => ({
        value: status,
        label: t(`subscriptions.statuses.${status}`),
      })),
    [t],
  )

  const filtered = Boolean(table.query.search || ownerFilter || creatorFilter || statusFilter)

  /**
   * What the auto-refresh button says while it is greyed *or* live.
   *
   * It is a tooltip rather than a label, and the button is icon-only: the row is already the widest
   * toolbar in the application, and a Russian `Продолжить автообновление` in it would push the
   * table sideways for a control that is one glyph wide.
   */
  const refreshTip = `${t(autoRefresh ? 'subscriptions.pauseRefresh' : 'subscriptions.resumeRefresh')} (${t('subscriptions.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  /**
   * Every row is expanded and the expand column carries no chevron: the strips below a row are
   * part of it, not something hidden behind a disclosure.
   */
  /**
   * Marks a row that is selected so its strips can follow.
   *
   * antd paints an expanded row's `<tr>` with its own fixed background, so the strips under a
   * selected subscription stayed unhighlighted however the row was selected. rc-table puts this
   * class on **body rows only** - the expanded `<tr>` is a row rc-table renders after it and never
   * names - so the stylesheet reaches the strips with the adjacent-sibling selector
   * (`tr.subscription-row-selected + tr.ant-table-expanded-row`) rather than through this class.
   */
  const rowClassName = (subscription: Subscription) =>
    selectedIds.some((id) => String(id) === subscription.id) ? 'subscription-row-selected' : ''

  const expandable = useMemo(
    () => ({
      // Forced-open strips with no toggle at all: the empty chevron column was the wide left gap
      // *and* the extra width that pushed the table past the card's right edge (design decision
      // 17). The strips are indented by their own cell instead.
      showExpandColumn: false,
      expandedRowKeys: (subscriptions?.items ?? []).map((row) => row.id),
      expandIcon: () => null,
      expandRowByClick: false,
      expandedRowRender: (subscription: Subscription) => (
        <SubscriptionSubrows subscription={subscription} />
      ),
    }),
    [subscriptions?.items],
  )

  return (
    <SubscriptionsListContext.Provider value={listActions}>
      <Card
        className="page-card subscriptions-table"
        title={t('subscriptions.listTitle')}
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
              canEdit ? t('subscriptions.bulk.menu') : t('subscriptions.noPermission'),
              <Dropdown menu={{ items: bulkItems, onClick: onBulkMenu }} disabled={!bulkEnabled}>
                <Button icon={<MoreOutlined />} loading={bulkBusy}>
                  {selectedIds.length > 0
                    ? t('subscriptions.bulk.menuWithCount', { count: selectedIds.length })
                    : t('subscriptions.bulk.menu')}
                </Button>
              </Dropdown>,
            )}
            <TableSearch
              value={table.searchText}
              onChange={table.setSearchText}
              onSearch={table.applySearch}
              labelKey="subscriptions.searchLabel"
              placeholderKey="subscriptions.searchPlaceholder"
              width={190}
            />
            <Select
              allowClear
              showSearch
              aria-label={t('subscriptions.filterAnyOwner')}
              style={{ width: 150 }}
              value={ownerFilter ?? undefined}
              options={ownerOptions}
              placeholder={t('subscriptions.filterAnyOwner')}
              optionFilterProp="label"
              onChange={chooseOwner}
            />
            <Select
              allowClear
              showSearch
              aria-label={t('subscriptions.filterAnyCreator')}
              style={{ width: 150 }}
              value={creatorFilter ?? undefined}
              options={creatorOptions}
              placeholder={t('subscriptions.filterAnyCreator')}
              optionFilterProp="label"
              onChange={chooseCreator}
            />
            <Select
              allowClear
              aria-label={t('subscriptions.filterAnyStatus')}
              style={{ width: 135 }}
              value={statusFilter ?? undefined}
              options={statusOptions}
              placeholder={t('subscriptions.filterAnyStatus')}
              onChange={chooseStatus}
            />
            <ResetColumnWidths
              label={t('subscriptions.resetWidths')}
              disabled={atDefaults}
              onClick={() => reset()}
            />
            {/* `hinted` only when the button is actually disabled: wrapping a working control in a
                "your group does not allow this" tooltip claims a refusal that never happens. */}
            {canEdit ? (
              <Button
                type="primary"
                icon={<PlusOutlined />}
                onClick={() => navigate(`${area}/subscriptions/add`)}
              >
                {t('subscriptions.addTitle')}
              </Button>
            ) : (
              hinted(
                t('subscriptions.noPermission'),
                <Button type="primary" icon={<PlusOutlined />} disabled>
                  {t('subscriptions.addTitle')}
                </Button>,
              )
            )}
          </Space>
        }
      >
        <ServerTable<Subscription, SubscriptionSortField>
          table={table}
          columns={columns}
          rows={subscriptions?.items ?? []}
          total={subscriptions?.total ?? 0}
          loading={loading}
          loadError={loadError}
          onRetry={() => void subscriptionsQuery.refetch()}
          tableWidth={tableWidth}
          emptyText={t(filtered ? 'subscriptions.noMatches' : 'subscriptions.empty')}
          showTotal={(total, [from, to]) => t('subscriptions.range', { from, to, total })}
          selection={{ selectedRowKeys: selectedIds, onChange: setSelectedIds }}
          expandable={expandable}
          rowClassName={rowClassName}
        />

        {/* The MAC dialog: one field, the row and the device kind it is about. A blank value
            clears the device, which is the same field clear the strip's delete action performs. */}
        <Modal
          title={t('subscriptions.changeMacTitle')}
          open={macDialog !== null}
          okText={t('subscriptions.changeMacOk')}
          cancelText={t('actions.cancel')}
          onOk={() => void macForm.submit()}
          onCancel={closeMacDialog}
        >
          {/* An antd `Input` inside an antd `Form`, not a raw `<input>`: the project uses antd
              controls only, and the form is what gives the field its label, its validation and its
              refusal placement for free. The value is canonicalized on save (the server accepts
              either separator and either case and stores `AA:BB:CC:DD:EE:FF`), and a blank value
              clears the device. */}
          <Form form={macForm} layout="vertical" onFinish={saveMac}>
            <Form.Item
              name="mac"
              label={t('subscriptions.changeMacLabel')}
              rules={[
                {
                  validator: (_, value: string | undefined) => {
                    const trimmed = (value ?? '').trim()

                    // Blank clears the device, so it is a valid answer rather than an error.
                    if (trimmed.length === 0) return Promise.resolve()

                    return isMac(trimmed)
                      ? Promise.resolve()
                      : Promise.reject(new Error(t('subscriptions.changeMacInvalid')))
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

        {/* The shared playlist download dialog: one instance per page, about the row clicked. */}
        <PlaylistDownloadModal
          open={playlistDownload !== null}
          target={playlistDownload}
          onClose={() => setPlaylistDownloadTarget(null)}
        />

        {/* The send-event dialog. The dialog is the journal feature's; the row it is about and
            whether it is open are this page's state, like `macDialog` above. The streams list
            it offers comes from the page-level read, because a feature imports neither another
            feature nor a page. */}
        {sendEventTarget !== null && (
          <SendEventModal
            target={sendEventTarget}
            channelOptions={channelOptions}
            onClose={() => setSendEventTarget(null)}
          />
        )}

        {/* The bulk plan change. The list is the one the filter loads, reused rather than asked
            for a second time; the sentence below says what a clearance costs. */}
        <Modal
          title={t('subscriptions.bulk.changeTariffTitle')}
          open={bulkDialog === 'tariff'}
          okText={t('subscriptions.bulk.apply')}
          okButtonProps={{ disabled: !bulkTariffId, loading: bulkBusy }}
          cancelText={t('actions.cancel')}
          onOk={() =>
            runBulk({ action: 'change-tariff', tariffPlanId: bulkTariffId ?? undefined }, closeBulkDialog)
          }
          onCancel={closeBulkDialog}
        >
          <Select
            showSearch
            allowClear
            aria-label={t('subscriptions.bulk.changeTariffPlaceholder')}
            style={{ width: '100%' }}
            value={bulkTariffId ?? undefined}
            options={planOptions}
            placeholder={t('subscriptions.bulk.changeTariffPlaceholder')}
            optionFilterProp="label"
            onChange={(value) => setBulkTariffId(value ?? null)}
          />
          <p style={{ margin: '12px 0 0' }}>{t('subscriptions.bulk.changeTariffHint')}</p>
        </Modal>

        {/* The bulk issuer change. Only administrators and resellers are offered, which is the
            rule the server enforces per row. */}
        <Modal
          title={t('subscriptions.bulk.changeCreatorTitle')}
          open={bulkDialog === 'creator'}
          okText={t('subscriptions.bulk.apply')}
          okButtonProps={{ disabled: !bulkCreatorId, loading: bulkBusy }}
          cancelText={t('actions.cancel')}
          onOk={() =>
            runBulk(
              { action: 'change-creator', resellerId: bulkCreatorId ?? undefined },
              closeBulkDialog,
            )
          }
          onCancel={closeBulkDialog}
        >
          <Select
            showSearch
            allowClear
            aria-label={t('subscriptions.bulk.changeCreatorPlaceholder')}
            style={{ width: '100%' }}
            value={bulkCreatorId ?? undefined}
            options={creatorOptions}
            placeholder={t('subscriptions.bulk.changeCreatorPlaceholder')}
            optionFilterProp="label"
            onChange={(value) => setBulkCreatorId(value ?? null)}
          />
        </Modal>

        {/* The bulk server pin: one picker over the same list the subscription form offers, and
            the `change-server` action carrying the chosen identifier. The sentence below says
            what the run does to a row that is already pinned, which is the one fact the picker
            cannot show. */}
        <Modal
          title={t('subscriptions.bulk.changeServerTitle')}
          open={bulkDialog === 'server'}
          okText={t('subscriptions.bulk.apply')}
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
            aria-label={t('subscriptions.bulk.changeServerPlaceholder')}
            style={{ width: '100%' }}
            value={bulkServerId ?? undefined}
            options={serverOptions}
            placeholder={t('subscriptions.bulk.changeServerPlaceholder')}
            optionFilterProp="label"
            onChange={(value) => setBulkServerId(value ?? null)}
          />
          <p style={{ margin: '12px 0 0' }}>{t('subscriptions.bulk.changeServerHint')}</p>
        </Modal>
      </Card>
    </SubscriptionsListContext.Provider>
  )
}
