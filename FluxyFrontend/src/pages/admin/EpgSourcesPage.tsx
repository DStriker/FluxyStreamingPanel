import { useNavigate } from 'react-router-dom'
import { App, Button, Card, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import {
  DeleteOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  UnorderedListOutlined,
} from '@ant-design/icons'
import { EPG_SOURCE_PAGE_SIZE } from '../../features/epg/api'
import type { EpgSourceSortField } from '../../features/epg/api'
import { reloadFailedSources } from '../../features/epg/reloadFailures'
import type { EpgSource } from '../../features/epg/types'
import {
  useDeleteEpgSource,
  useReloadEpg,
} from '../../features/epg/hooks/mutations'
import { useEpgSources } from '../../features/epg/hooks/queries'
import { useProfile } from '../../features/profile/hooks/queries'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../components/table'
import { useColumnWidths, useRowAction, useServerTable } from '../../hooks/table'
import { formatTimestamp } from '../../utils/dateFormat'
import { hinted } from '../../utils/hinted'
import { messageForError, successTextFor, textForCode } from '../../utils/http'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { tableResults } from '../../utils/tableResults'
import { idCell, textCell } from '../../utils/tableCells'
import { actionsColumnWidth } from '../../utils/tableWidths'

/** The six columns, in the order they are drawn. */
type EpgColumnKey = 'id' | 'name' | 'url' | 'daysKeep' | 'lastEpgUpdatedAt' | 'actions'

const COLUMN_KEYS: readonly EpgColumnKey[] = [
  'id',
  'name',
  'url',
  'daysKeep',
  'lastEpgUpdatedAt',
  'actions',
]

/**
 * The width each column starts at. The six sum to **1190** - the same total every other
 * table here reaches - and the name takes the room the rest does not need, because it is the
 * one column nothing truncates a second time. The actions column is exactly as wide as the
 * three buttons a row draws.
 */
const FIXED_COLUMN_WIDTHS = {
  id: 100,
  url: 380,
  daysKeep: 140,
  lastEpgUpdatedAt: 200,
}

const ACTIONS_WIDTH = actionsColumnWidth(3)
const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<EpgColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.epgSources.columnWidths'

interface EpgSourcesPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The admin's programme guide sources: the page behind `nav.items.epgManage`.
 *
 * Paging, search and sorting are server side, for the reason every other table's are:
 * `total`. **There is no selection column and no bulk menu** - the owner asked for neither,
 * and a source is one row an operator edits rather than a set they run together.
 *
 * The toolbar's "Reload EPG" button runs the manual whole-installation reload
 * (`POST /admin/epg-sources/reload`). It is enabled only once the profile has answered and
 * grants `editEpgSources`: an unanswered profile draws it plainly disabled without accusing the
 * visitor, an answered profile without the grant draws it disabled with the no-permission reason
 * attached, and an allowed click shows loading (no confirmation dialog) and calls the endpoint
 * with the CSRF token minted at call time. A clean sweep reports its counts in a success toast;
 * a sweep with failed sources keeps its warning toast **and** opens an informational modal that
 * names each failed source with its localized failure reason (`failedSources`, with an old
 * server omitting the list falling back to the warning toast alone). Either way the list is
 * refetched so the "last refreshed" column updates; a refusal (such as
 * `409 epg_reload_in_progress`) is shown as a localized error toast and nothing else.
 *
 * The row whose purpose is not a write is **Channels**, and it sits among the row actions
 * rather than in the toolbar for the same reason the groups table's "show accounts" does:
 * which source's channels to look at is a decision about *this row*.
 */
export default function EpgSourcesPage(_props: EpgSourcesPageProps) {
  const { t, i18n } = useTranslation()
  const { message, modal } = App.useApp()
  const navigate = useNavigate()
  const session = useSession()

  const table = useServerTable<EpgSource, EpgSourceSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'url', 'daysKeep', 'lastEpgUpdatedAt'],
    pageSize: EPG_SOURCE_PAGE_SIZE,
  })

  const sourcesQuery = useEpgSources(table.query)
  const { data: sources, loadError, loading } = tableResults(sourcesQuery)

  const profileQuery = useProfile()
  const profileAnswered = profileQuery.data !== undefined
  const granted = profileQuery.data?.permissions ?? []
  const canEdit = granted.includes('editEpgSources')
  const reloadAllowed = profileAnswered && canEdit

  const locale = i18n.resolvedLanguage ?? i18n.language
  const timeZone = profileQuery.data?.timeZone ?? null

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<EpgColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''

  const removeSource = useDeleteEpgSource()
  const reload = useReloadEpg()

  const { busyId, confirmDelete: askDelete } = useRowAction<EpgSource>({
    refetch: () => void sourcesQuery.refetch(),
    rows: sources?.items,
    page: table.page,
    setPage: table.setPage,
  })

  const resizer = (key: EpgColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('epgSources.resizeColumn', { column: t(`epgSources.columns.${key}`) }))

  const confirmDelete = (source: EpgSource) =>
    askDelete(source, {
      name: source.name,
      titleKey: 'epgSources.deleteConfirmTitle',
      bodyKey: 'epgSources.deleteConfirmBody',
      okKey: 'epgSources.deleteConfirmOk',
      run: () => removeSource.mutateAsync({ id: source.id }),
    })

  const runReload = async () => {
    if (!reloadAllowed || reload.isPending) return

    try {
      const result = await reload.mutateAsync({})
      const counts = {
        considered: result.sourcesConsidered,
        refreshed: result.sourcesRefreshed,
        failed: result.sourcesFailed,
        stored: result.programmesStored,
        skipped: result.programmesSkipped,
        pruned: result.rowsPruned,
      }
      const text = successTextFor(result, counts)
      const failures = reloadFailedSources(result)

      if (result.sourcesFailed === 0) {
        message.success(text)
      } else {
        message.warning(text)

        if (failures.length > 0) {
          modal.info({
            title: t('epgSources.reloadFailedTitle'),
            okText: t('actions.ok'),
            content: (
              <div>
                <p style={{ marginBottom: 8 }}>{text}</p>
                <p style={{ marginBottom: 8 }}>{t('epgSources.reloadFailedKept')}</p>
                <ul
                  style={{
                    margin: 0,
                    paddingLeft: 20,
                    maxHeight: 240,
                    overflowY: 'auto',
                  }}
                >
                  {failures.map((failure) => (
                    <li key={failure.id} style={{ overflowWrap: 'anywhere' }}>
                      {failure.name} — {textForCode(failure.code) ?? failure.code}
                    </li>
                  ))}
                </ul>
              </div>
            ),
          })
        }
      }

      void sourcesQuery.refetch()
    } catch (error) {
      message.error(messageForError(error))
    }
  }

  const columns: TableColumnsType<EpgSource> = [
    {
      title: t('epgSources.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('epgSources.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      sorter: true,
      sortOrder: table.orderOf('name'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: textCell,
    },
    {
      title: t('epgSources.columns.url'),
      dataIndex: 'url',
      key: 'url',
      width: widths.url,
      sorter: true,
      sortOrder: table.orderOf('url'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('url'),
      render: textCell,
    },
    {
      title: t('epgSources.columns.daysKeep'),
      dataIndex: 'daysKeep',
      key: 'daysKeep',
      width: widths.daysKeep,
      sorter: true,
      sortOrder: table.orderOf('daysKeep'),
      align: 'center',
      onHeaderCell: () => resizer('daysKeep'),
    },
    {
      title: t('epgSources.columns.lastEpgUpdatedAt'),
      dataIndex: 'lastEpgUpdatedAt',
      key: 'lastEpgUpdatedAt',
      width: widths.lastEpgUpdatedAt,
      sorter: true,
      sortOrder: table.orderOf('lastEpgUpdatedAt'),
      onHeaderCell: () => resizer('lastEpgUpdatedAt'),
      render: (value: string | null) => formatTimestamp(value, locale, timeZone),
    },
    {
      title: t('epgSources.columns.actions'),
      key: 'actions',
      width: widths.actions,
      onHeaderCell: () => resizer('actions'),
      render: (_, source) => {
        const busy = busyId === source.id

        const actions: RowAction[] = [
          {
            key: 'channels',
            label: t('epgSources.actions.channels'),
            icon: <UnorderedListOutlined />,
            onClick: () => navigate(`${area}/epg-sources/${source.id}/channels`),
          },
          {
            key: 'edit',
            label: canEdit ? t('epgSources.actions.edit') : t('epgSources.noPermission'),
            icon: <EditOutlined />,
            disabled: !canEdit,
            onClick: () => navigate(`${area}/epg-sources/${source.id}`),
          },
          {
            key: 'delete',
            label: canEdit ? t('epgSources.actions.delete') : t('epgSources.noPermission'),
            icon: <DeleteOutlined />,
            danger: true,
            disabled: !canEdit || busy,
            onClick: () => confirmDelete(source),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  const filtered = Boolean(table.query.search)

  const reloadButton = (
    <Button
      icon={<ReloadOutlined />}
      loading={reload.isPending}
      disabled={!reloadAllowed || reload.isPending}
      onClick={() => void runReload()}
    >
      {t('epgSources.reload')}
    </Button>
  )

  const disabledReloadButton = (
    <Button icon={<ReloadOutlined />} disabled>
      {t('epgSources.reload')}
    </Button>
  )

  // Three permission states, and only the answered refusal accuses: while the profile is still
  // pending the button is simply disabled, while an answered profile without the grant gets the
  // reason attached through `hinted`, and the allowed state carries no refusal wrapper at all.
  const reloadControl = !profileAnswered
    ? disabledReloadButton
    : canEdit
      ? reloadButton
      : hinted(t('epgSources.noPermission'), disabledReloadButton)

  return (
    <Card
      className="page-card"
      title={t('epgSources.listTitle')}
      extra={
        <Space wrap>
          {reloadControl}
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="epgSources.searchLabel"
            placeholderKey="epgSources.searchPlaceholder"
            width={200}
          />
          <ResetColumnWidths
            label={t('epgSources.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
          <Button
            type="primary"
            icon={<PlusOutlined />}
            disabled={!canEdit}
            onClick={() => navigate(`${area}/epg-sources/add`)}
          >
            {t('epgSources.addTitle')}
          </Button>
        </Space>
      }
    >
      <ServerTable<EpgSource, EpgSourceSortField>
        table={table}
        columns={columns}
        rows={sources?.items ?? []}
        total={sources?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void sourcesQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'epgSources.noMatches' : 'epgSources.empty')}
        showTotal={(total, [from, to]) => t('epgSources.range', { from, to, total })}
      />
    </Card>
  )
}
