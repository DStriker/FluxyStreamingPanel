import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { Button, Card, Image, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { PlayCircleOutlined } from '@ant-design/icons'
import { VIDEO_STREAMS_PAGE_SIZE } from '../../../features/video-streams/api'
import type { ClientVideoStreamSortField } from '../../../features/video-streams/api'
import { useClientVideoStreams } from '../../../features/video-streams/hooks/queries'
import type { ClientVideoStream } from '../../../features/video-streams/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'
import { menuItemPath } from '../../../utils/navigation'

type VideoStreamsColumnKey = 'id' | 'icon' | 'name' | 'category'

const COLUMN_KEYS: readonly VideoStreamsColumnKey[] = ['id', 'icon', 'name', 'category']

const DEFAULT_COLUMN_WIDTHS: Record<VideoStreamsColumnKey, number> = {
  id: 110,
  icon: 90,
  name: 600,
  category: 390,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.videoStreams.columnWidths'

/**
 * The client's read-only active video streams catalogue: four columns, search by name and
 * name/category sorting. No status, type, source, EPG or write controls.
 */
export default function VideoStreamsPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()

  const table = useServerTable<ClientVideoStream, ClientVideoStreamSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category'],
    pageSize: VIDEO_STREAMS_PAGE_SIZE,
  })

  const streamsQuery = useClientVideoStreams(table.query)
  const { data: streams, loadError, loading } = tableResults(streamsQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<VideoStreamsColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const resizer = (key: VideoStreamsColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('videoStreams.resizeColumn', { column: t(`videoStreams.columns.${key}`) }))

  const columns: TableColumnsType<ClientVideoStream> = [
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
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('clientContent.titles.videoStreams')}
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
          <ResetColumnWidths
            label={t('videoStreams.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
          <Button
            icon={<PlayCircleOutlined />}
            onClick={() => navigate(menuItemPath('Client', 'player') ?? '/client/player')}
          >
            {t('player.open')}
          </Button>
        </Space>
      }
    >
      <ServerTable<ClientVideoStream, ClientVideoStreamSortField>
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
