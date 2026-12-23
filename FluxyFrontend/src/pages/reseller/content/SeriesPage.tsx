import { useMemo } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { Card, Image, Select, Space, Tag } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { UnorderedListOutlined } from '@ant-design/icons'
import { CONTENT_TYPE_PARAMS } from '../../../features/content-categories/api'
import { useResellerContentCategories } from '../../../features/content-categories/hooks/queries'
import { SERIES_PAGE_SIZE } from '../../../features/series/api'
import type { SeriesSortField } from '../../../features/series/api'
import { useResellerSeries } from '../../../features/series/hooks/queries'
import type { Series, SeriesStatus } from '../../../features/series/types'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { areaForRole } from '../../../utils/session'
import { useSession } from '../../../utils/sessionContext'
import { idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'
import { enumParam, withFilter } from '../../../utils/tableParams'

/** The eight columns, in the order they are drawn. */
type SeriesColumnKey =
  | 'id'
  | 'poster'
  | 'name'
  | 'category'
  | 'status'
  | 'seasons'
  | 'episodes'
  | 'actions'

const COLUMN_KEYS: readonly SeriesColumnKey[] = [
  'id',
  'poster',
  'name',
  'category',
  'status',
  'seasons',
  'episodes',
  'actions',
]

/**
 * The width each column starts at; the name takes the rest of the 1190 total after the one
 * Episodes action column is sized for exactly one button.
 */
const FIXED_COLUMN_WIDTHS = {
  id: 80,
  poster: 90,
  category: 150,
  status: 140,
  seasons: 100,
  episodes: 100,
}

/** Wide enough for the actions header in both languages as well as the one row icon. */
const ACTIONS_WIDTH = 110
const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<SeriesColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.series.columnWidths'

const STATUSES: SeriesStatus[] = ['Active', 'Inactive']

interface SeriesPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's read-only series page.
 *
 * Paging, search, filtering and sorting live in the address. The only row action is the
 * navigation to the series' episodes; there is no publish, edit, delete or selection.
 */
export default function SeriesPage(_props: SeriesPageProps) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<Series, SeriesSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category', 'status', 'seasons', 'episodes'],
    pageSize: SERIES_PAGE_SIZE,
  })

  const categoryFilter = searchParams.get('categoryId') || null
  const statusFilter = enumParam(searchParams, 'status', STATUSES)

  const seriesQuery = useResellerSeries({
    ...table.query,
    categoryId: categoryFilter,
    status: statusFilter,
  })
  const { data: series, loadError, loading } = tableResults(seriesQuery)

  const categoriesQuery = useResellerContentCategories(CONTENT_TYPE_PARAMS.Series)
  const categories = categoriesQuery.data?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<SeriesColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''

  const chooseCategory = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'categoryId', value), { replace: true })

  const chooseStatus = (value: SeriesStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const resizer = (key: SeriesColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('series.resizeColumn', { column: t(`series.columns.${key}`) }))

  const columns: TableColumnsType<Series> = [
    {
      title: t('series.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('series.columns.poster'),
      dataIndex: 'posterUrl',
      key: 'poster',
      width: widths.poster,
      align: 'center',
      onHeaderCell: () => resizer('poster'),
      render: (value: string | null) =>
        value ? (
          <Image
            src={value}
            alt=""
            width={40}
            height={56}
            preview={false}
            style={{ objectFit: 'cover', borderRadius: 4 }}
          />
        ) : (
          <span>—</span>
        ),
    },
    {
      title: t('series.columns.name'),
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
      title: t('series.columns.category'),
      dataIndex: 'categoryName',
      key: 'category',
      width: widths.category,
      sorter: true,
      sortOrder: table.orderOf('category'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('category'),
      render: textCell,
    },
    {
      title: t('series.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: widths.status,
      sorter: true,
      sortOrder: table.orderOf('status'),
      onHeaderCell: () => resizer('status'),
      render: (value: SeriesStatus) => (
        <Tag color={value === 'Active' ? 'green' : 'default'} style={{ marginInlineEnd: 0 }}>
          {t(`series.statuses.${value}`)}
        </Tag>
      ),
    },
    {
      title: t('series.columns.seasons'),
      dataIndex: 'seasonsCount',
      key: 'seasons',
      width: widths.seasons,
      sorter: true,
      sortOrder: table.orderOf('seasons'),
      align: 'center',
      onHeaderCell: () => resizer('seasons'),
    },
    {
      title: t('series.columns.episodes'),
      dataIndex: 'episodesCount',
      key: 'episodes',
      width: widths.episodes,
      sorter: true,
      sortOrder: table.orderOf('episodes'),
      align: 'center',
      onHeaderCell: () => resizer('episodes'),
    },
    {
      title: t('series.columns.actions'),
      key: 'actions',
      width: widths.actions,
      onHeaderCell: () => resizer('actions'),
      render: (_, item) => {
        const actions: RowAction[] = [
          {
            key: 'episodes',
            label: t('series.actions.episodes'),
            icon: <UnorderedListOutlined />,
            onClick: () => navigate(`${area}/series/${item.id}/episodes`),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  const categoryOptions = useMemo(
    () => categories.map((category) => ({ value: category.id, label: category.name })),
    [categories],
  )

  const statusOptions = useMemo(
    () => STATUSES.map((status) => ({ value: status, label: t(`series.statuses.${status}`) })),
    [t],
  )

  const filtered = Boolean(table.query.search || categoryFilter || statusFilter)

  return (
    <Card
      className="page-card"
      title={t('resellerContent.titles.series')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="series.searchLabel"
            placeholderKey="series.searchPlaceholder"
            width={180}
          />
          <Select
            allowClear
            aria-label={t('series.columns.category')}
            style={{ width: 160 }}
            value={categoryFilter ?? undefined}
            options={categoryOptions}
            placeholder={t('series.filterAnyCategory')}
            onChange={chooseCategory}
          />
          <Select
            allowClear
            aria-label={t('series.columns.status')}
            style={{ width: 125 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('series.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <ResetColumnWidths
            label={t('series.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<Series, SeriesSortField>
        table={table}
        columns={columns}
        rows={series?.items ?? []}
        total={series?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void seriesQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'series.noMatches' : 'series.empty')}
        showTotal={(total, [from, to]) => t('series.range', { from, to, total })}
      />
    </Card>
  )
}
