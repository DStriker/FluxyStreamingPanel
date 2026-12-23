import { useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Card, Image, Select, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { CONTENT_TYPE_PARAMS } from '../../../features/content-categories/api'
import { useResellerContentCategories } from '../../../features/content-categories/hooks/queries'
import { AUDIO_STREAMS_PAGE_SIZE } from '../../../features/audio-streams/api'
import type { AudioStreamSortField } from '../../../features/audio-streams/api'
import StreamStateCell from '../../../features/audio-streams/components/StreamStateCell'
import { useResellerAudioStreams } from '../../../features/audio-streams/hooks/queries'
import type {
  AudioStreamStatus,
  AudioStreamType,
  ResellerAudioStream,
} from '../../../features/audio-streams/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { tableResults } from '../../../utils/tableResults'
import { idCell, textCell } from '../../../utils/tableCells'
import { enumParam, withFilter } from '../../../utils/tableParams'

/** The five read-only columns, in the order they are drawn. */
type AudioStreamsColumnKey = 'id' | 'icon' | 'name' | 'category' | 'status'

const COLUMN_KEYS: readonly AudioStreamsColumnKey[] = [
  'id',
  'icon',
  'name',
  'category',
  'status',
]

/** The width each column starts at; the name takes the rest of the 1190 total. */
const FIXED_COLUMN_WIDTHS = {
  id: 100,
  icon: 70,
  category: 170,
  status: 150,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<AudioStreamsColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.audioStreams.columnWidths'

const STATUSES: AudioStreamStatus[] = ['Stopped', 'Running']
const TYPES: AudioStreamType[] = ['OnDemand', 'Redirect']

interface AudioStreamsPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's read-only audio streams page.
 *
 * Paging, search, filtering and sorting are server side and live in the address. There is
 * no selection, no bulk controls and no row actions.
 */
export default function AudioStreamsPage(_props: AudioStreamsPageProps) {
  const { t } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<ResellerAudioStream, AudioStreamSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category', 'status', 'type'],
    pageSize: AUDIO_STREAMS_PAGE_SIZE,
  })

  const categoryFilter = searchParams.get('categoryId') || null
  const statusFilter = enumParam(searchParams, 'status', STATUSES)
  const typeFilter = enumParam(searchParams, 'type', TYPES)

  const streamsQuery = useResellerAudioStreams({
    ...table.query,
    categoryId: categoryFilter,
    status: statusFilter,
    type: typeFilter,
  })
  const { data: streams, loadError, loading } = tableResults(streamsQuery)

  const categoriesQuery = useResellerContentCategories(CONTENT_TYPE_PARAMS.AudioStream)
  const categories = categoriesQuery.data?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<AudioStreamsColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const chooseCategory = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'categoryId', value), { replace: true })

  const chooseStatus = (value: AudioStreamStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const chooseType = (value: AudioStreamType | undefined) =>
    setSearchParams(withFilter(searchParams, 'type', value), { replace: true })

  const resizer = (key: AudioStreamsColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('audioStreams.resizeColumn', { column: t(`audioStreams.columns.${key}`) }))

  const columns: TableColumnsType<ResellerAudioStream> = [
    {
      title: t('audioStreams.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('audioStreams.columns.icon'),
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
      title: t('audioStreams.columns.name'),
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
      title: t('audioStreams.columns.category'),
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
      title: t('audioStreams.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: widths.status,
      sorter: true,
      sortOrder: table.orderOf('status'),
      onHeaderCell: () => resizer('status'),
      render: (value: AudioStreamStatus, stream: ResellerAudioStream) => (
        <StreamStateCell status={value} type={stream.type} />
      ),
    },
  ]

  const categoryOptions = useMemo(
    () => categories.map((category) => ({ value: category.id, label: category.name })),
    [categories],
  )

  const statusOptions = useMemo(
    () => STATUSES.map((status) => ({ value: status, label: t(`audioStreams.statuses.${status}`) })),
    [t],
  )

  const typeOptions = useMemo(
    () => TYPES.map((type) => ({ value: type, label: t(`audioStreams.types.${type}`) })),
    [t],
  )

  const filtered = Boolean(table.query.search || categoryFilter || statusFilter || typeFilter)

  return (
    <Card
      className="page-card"
      title={t('resellerContent.titles.audioStreams')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="audioStreams.searchLabel"
            placeholderKey="audioStreams.searchPlaceholder"
            width={180}
          />
          <Select
            allowClear
            aria-label={t('audioStreams.columns.category')}
            style={{ width: 160 }}
            value={categoryFilter ?? undefined}
            options={categoryOptions}
            placeholder={t('audioStreams.filterAnyCategory')}
            onChange={chooseCategory}
          />
          <Select
            allowClear
            aria-label={t('audioStreams.columns.status')}
            style={{ width: 125 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('audioStreams.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <Select
            allowClear
            aria-label={t('audioStreams.columns.type')}
            style={{ width: 170 }}
            value={typeFilter ?? undefined}
            options={typeOptions}
            placeholder={t('audioStreams.filterAnyType')}
            onChange={chooseType}
          />
          <ResetColumnWidths
            label={t('audioStreams.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ResellerAudioStream, AudioStreamSortField>
        table={table}
        columns={columns}
        rows={streams?.items ?? []}
        total={streams?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void streamsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'audioStreams.noMatches' : 'audioStreams.empty')}
        showTotal={(total, [from, to]) => t('audioStreams.range', { from, to, total })}
      />
    </Card>
  )
}
