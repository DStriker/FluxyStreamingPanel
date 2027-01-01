import { useMemo } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { Button, Card, Image, Select, Space, Tag } from 'antd'
import type { TableColumnsType } from 'antd'
import { PlayCircleOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { CONTENT_TYPE_PARAMS } from '../../../features/content-categories/api'
import { useResellerContentCategories } from '../../../features/content-categories/hooks/queries'
import { VIDEO_STREAMS_PAGE_SIZE } from '../../../features/video-streams/api'
import type { VideoStreamSortField } from '../../../features/video-streams/api'
import StreamStateCell from '../../../features/video-streams/components/StreamStateCell'
import { useResellerVideoStreams } from '../../../features/video-streams/hooks/queries'
import type {
  ResellerVideoStream,
  VideoStreamStatus,
  VideoStreamType,
} from '../../../features/video-streams/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { tableResults } from '../../../utils/tableResults'
import { idCell, textCell } from '../../../utils/tableCells'
import { enumParam, withFilter } from '../../../utils/tableParams'
import { menuItemPath } from '../../../utils/navigation'

/** The six read-only columns, in the order they are drawn. */
type VideoStreamsColumnKey = 'id' | 'icon' | 'name' | 'category' | 'status' | 'epg'

const COLUMN_KEYS: readonly VideoStreamsColumnKey[] = [
  'id',
  'icon',
  'name',
  'category',
  'status',
  'epg',
]

/**
 * The width each column starts at. The fixed columns leave the name the rest of the 1190
 * total every table here reaches; there is no actions or selection column on this screen.
 */
const FIXED_COLUMN_WIDTHS = {
  id: 100,
  icon: 70,
  category: 170,
  status: 150,
  epg: 90,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<VideoStreamsColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.videoStreams.columnWidths'

const STATUSES: VideoStreamStatus[] = ['Stopped', 'Running']
const TYPES: VideoStreamType[] = [
  'Permanent',
  'OnDemand',
  'Redirect',
  'OnlineSeries',
  'VodPlaylist',
  'FilePlaylist',
]

interface VideoStreamsPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's read-only video streams page.
 *
 * Paging, search, filtering and sorting are server side and live in the address, through
 * the shared table hooks. There is no selection, no bulk controls and no row actions: this
 * panel reads the catalogue only.
 */
export default function VideoStreamsPage(_props: VideoStreamsPageProps) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<ResellerVideoStream, VideoStreamSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category', 'status', 'type'],
    pageSize: VIDEO_STREAMS_PAGE_SIZE,
  })

  const categoryFilter = searchParams.get('categoryId') || null
  const statusFilter = enumParam(searchParams, 'status', STATUSES)
  const typeFilter = enumParam(searchParams, 'type', TYPES)

  const streamsQuery = useResellerVideoStreams({
    ...table.query,
    categoryId: categoryFilter,
    status: statusFilter,
    type: typeFilter,
  })
  const { data: streams, loadError, loading } = tableResults(streamsQuery)

  const categoriesQuery = useResellerContentCategories(CONTENT_TYPE_PARAMS.VideoStream)
  const categories = categoriesQuery.data?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<VideoStreamsColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const chooseCategory = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'categoryId', value), { replace: true })

  const chooseStatus = (value: VideoStreamStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const chooseType = (value: VideoStreamType | undefined) =>
    setSearchParams(withFilter(searchParams, 'type', value), { replace: true })

  const resizer = (key: VideoStreamsColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('videoStreams.resizeColumn', { column: t(`videoStreams.columns.${key}`) }))

  const columns: TableColumnsType<ResellerVideoStream> = [
    {
      title: t('videoStreams.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('videoStreams.columns.icon'),
      dataIndex: 'logoUrl',
      key: 'icon',
      width: widths.icon,
      align: 'center',
      onHeaderCell: () => resizer('icon'),
      render: (value: string | null) =>
        value ? (
          <Image
            src={value}
            alt=""
            width={28}
            height={28}
            preview={false}
            style={{ objectFit: 'contain' }}
          />
        ) : (
          <span>—</span>
        ),
    },
    {
      title: t('videoStreams.columns.name'),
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
      title: t('videoStreams.columns.category'),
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
      title: t('videoStreams.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: widths.status,
      sorter: true,
      sortOrder: table.orderOf('status'),
      onHeaderCell: () => resizer('status'),
      render: (value: VideoStreamStatus, stream: ResellerVideoStream) => (
        <StreamStateCell status={value} type={stream.type} />
      ),
    },
    {
      title: t('videoStreams.columns.epg'),
      dataIndex: 'hasEpg',
      key: 'epg',
      width: widths.epg,
      align: 'center',
      onHeaderCell: () => resizer('epg'),
      render: (value: boolean) =>
        value ? (
          <Tag color="processing" style={{ marginInlineEnd: 0 }}>
            {t('videoStreams.epgOn')}
          </Tag>
        ) : (
          <Tag style={{ marginInlineEnd: 0 }}>{t('videoStreams.epgOff')}</Tag>
        ),
    },
  ]

  const categoryOptions = useMemo(
    () => categories.map((category) => ({ value: category.id, label: category.name })),
    [categories],
  )

  const statusOptions = useMemo(
    () => STATUSES.map((status) => ({ value: status, label: t(`videoStreams.statuses.${status}`) })),
    [t],
  )

  const typeOptions = useMemo(
    () => TYPES.map((type) => ({ value: type, label: t(`videoStreams.types.${type}`) })),
    [t],
  )

  const filtered = Boolean(table.query.search || categoryFilter || statusFilter || typeFilter)

  return (
    <Card
      className="page-card"
      title={t('resellerContent.titles.videoStreams')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="videoStreams.searchLabel"
            placeholderKey="videoStreams.searchPlaceholder"
            width={180}
          />
          <Select
            allowClear
            aria-label={t('videoStreams.columns.category')}
            style={{ width: 160 }}
            value={categoryFilter ?? undefined}
            options={categoryOptions}
            placeholder={t('videoStreams.filterAnyCategory')}
            onChange={chooseCategory}
          />
          <Select
            allowClear
            aria-label={t('videoStreams.columns.status')}
            style={{ width: 125 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('videoStreams.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <Select
            allowClear
            aria-label={t('videoStreams.columns.type')}
            style={{ width: 170 }}
            value={typeFilter ?? undefined}
            options={typeOptions}
            placeholder={t('videoStreams.filterAnyType')}
            onChange={chooseType}
          />
          <ResetColumnWidths
            label={t('videoStreams.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
          <Button
            icon={<PlayCircleOutlined />}
            onClick={() => navigate(menuItemPath('Reseller', 'player') ?? '/reseller/player')}
          >
            {t('player.open')}
          </Button>
        </Space>
      }
    >
      <ServerTable<ResellerVideoStream, VideoStreamSortField>
        table={table}
        columns={columns}
        rows={streams?.items ?? []}
        total={streams?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void streamsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'videoStreams.noMatches' : 'videoStreams.empty')}
        showTotal={(total, [from, to]) => t('videoStreams.range', { from, to, total })}
      />
    </Card>
  )
}
