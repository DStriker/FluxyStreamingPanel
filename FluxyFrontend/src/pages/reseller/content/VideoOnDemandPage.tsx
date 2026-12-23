import { useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Card, Image, Select, Space, Tag } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { CONTENT_TYPE_PARAMS } from '../../../features/content-categories/api'
import { useResellerContentCategories } from '../../../features/content-categories/hooks/queries'
import { VIDEO_ON_DEMAND_PAGE_SIZE } from '../../../features/video-on-demand/api'
import type { VideoOnDemandSortField } from '../../../features/video-on-demand/api'
import { useResellerVideoOnDemand } from '../../../features/video-on-demand/hooks/queries'
import type {
  VideoOnDemand,
  VideoOnDemandStatus,
  VideoOnDemandType,
} from '../../../features/video-on-demand/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { dashedCell, idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'
import { enumParam, withFilter } from '../../../utils/tableParams'

/** The seven read-only columns, in the order they are drawn. */
type VodColumnKey = 'id' | 'poster' | 'name' | 'category' | 'status' | 'releaseDate' | 'rating'

const COLUMN_KEYS: readonly VodColumnKey[] = [
  'id',
  'poster',
  'name',
  'category',
  'status',
  'releaseDate',
  'rating',
]

/** The width each column starts at; the name takes the rest of the 1190 total. */
const FIXED_COLUMN_WIDTHS = {
  id: 100,
  poster: 100,
  category: 170,
  status: 160,
  releaseDate: 140,
  rating: 100,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<VodColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.videoOnDemand.columnWidths'

const STATUSES: VideoOnDemandStatus[] = ['Active', 'Inactive']
const TYPES: VideoOnDemandType[] = ['Relay', 'Redirect']

interface VideoOnDemandPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's read-only on-demand page.
 *
 * Paging, search, filtering and sorting are server side and live in the address. There is
 * no play, transcode, edit or delete action and no selection.
 */
export default function VideoOnDemandPage(_props: VideoOnDemandPageProps) {
  const { t } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<VideoOnDemand, VideoOnDemandSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category', 'status', 'type', 'releaseDate', 'rating'],
    pageSize: VIDEO_ON_DEMAND_PAGE_SIZE,
  })

  const categoryFilter = searchParams.get('categoryId') || null
  const statusFilter = enumParam(searchParams, 'status', STATUSES)
  const typeFilter = enumParam(searchParams, 'type', TYPES)

  const videosQuery = useResellerVideoOnDemand({
    ...table.query,
    categoryId: categoryFilter,
    status: statusFilter,
    type: typeFilter,
  })
  const { data: videos, loadError, loading } = tableResults(videosQuery)

  const categoriesQuery = useResellerContentCategories(CONTENT_TYPE_PARAMS.VideoOnDemand)
  const categories = categoriesQuery.data?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<VodColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const chooseCategory = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'categoryId', value), { replace: true })

  const chooseStatus = (value: VideoOnDemandStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const chooseType = (value: VideoOnDemandType | undefined) =>
    setSearchParams(withFilter(searchParams, 'type', value), { replace: true })

  const resizer = (key: VodColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('videoOnDemand.resizeColumn', { column: t(`videoOnDemand.columns.${key}`) }))

  const columns: TableColumnsType<VideoOnDemand> = [
    {
      title: t('videoOnDemand.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('videoOnDemand.columns.poster'),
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
      title: t('videoOnDemand.columns.name'),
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
      title: t('videoOnDemand.columns.category'),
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
      title: t('videoOnDemand.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: widths.status,
      sorter: true,
      sortOrder: table.orderOf('status'),
      onHeaderCell: () => resizer('status'),
      render: (value: VideoOnDemandStatus, video: VideoOnDemand) => (
        <Space direction="vertical" size={0}>
          <Tag color={value === 'Active' ? 'green' : 'default'} style={{ marginInlineEnd: 0 }}>
            {t(`videoOnDemand.statuses.${value}`)}
          </Tag>
          <span style={{ fontSize: 12, opacity: 0.65 }}>
            {t(`videoOnDemand.types.${video.type}`)}
          </span>
        </Space>
      ),
    },
    {
      title: t('videoOnDemand.columns.releaseDate'),
      dataIndex: 'releaseDate',
      key: 'releaseDate',
      width: widths.releaseDate,
      sorter: true,
      sortOrder: table.orderOf('releaseDate'),
      onHeaderCell: () => resizer('releaseDate'),
      render: dashedCell,
    },
    {
      title: t('videoOnDemand.columns.rating'),
      dataIndex: 'rating',
      key: 'rating',
      width: widths.rating,
      sorter: true,
      sortOrder: table.orderOf('rating'),
      align: 'center',
      onHeaderCell: () => resizer('rating'),
      render: (value: number | null) => (value === null ? <span>—</span> : value.toFixed(1)),
    },
  ]

  const categoryOptions = useMemo(
    () => categories.map((category) => ({ value: category.id, label: category.name })),
    [categories],
  )

  const statusOptions = useMemo(
    () =>
      STATUSES.map((status) => ({ value: status, label: t(`videoOnDemand.statuses.${status}`) })),
    [t],
  )

  const typeOptions = useMemo(
    () => TYPES.map((type) => ({ value: type, label: t(`videoOnDemand.types.${type}`) })),
    [t],
  )

  const filtered = Boolean(table.query.search || categoryFilter || statusFilter || typeFilter)

  return (
    <Card
      className="page-card"
      title={t('resellerContent.titles.videoOnDemand')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="videoOnDemand.searchLabel"
            placeholderKey="videoOnDemand.searchPlaceholder"
            width={180}
          />
          <Select
            allowClear
            aria-label={t('videoOnDemand.columns.category')}
            style={{ width: 160 }}
            value={categoryFilter ?? undefined}
            options={categoryOptions}
            placeholder={t('videoOnDemand.filterAnyCategory')}
            onChange={chooseCategory}
          />
          <Select
            allowClear
            aria-label={t('videoOnDemand.columns.status')}
            style={{ width: 125 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('videoOnDemand.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <Select
            allowClear
            aria-label={t('videoOnDemand.columns.type')}
            style={{ width: 150 }}
            value={typeFilter ?? undefined}
            options={typeOptions}
            placeholder={t('videoOnDemand.filterAnyType')}
            onChange={chooseType}
          />
          <ResetColumnWidths
            label={t('videoOnDemand.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<VideoOnDemand, VideoOnDemandSortField>
        table={table}
        columns={columns}
        rows={videos?.items ?? []}
        total={videos?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void videosQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'videoOnDemand.noMatches' : 'videoOnDemand.empty')}
        showTotal={(total, [from, to]) => t('videoOnDemand.range', { from, to, total })}
      />
    </Card>
  )
}
