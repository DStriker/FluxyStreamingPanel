import { useTranslation } from 'react-i18next'
import { Card, Image, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { AUDIO_STREAMS_PAGE_SIZE } from '../../../features/audio-streams/api'
import type { ClientAudioStreamSortField } from '../../../features/audio-streams/api'
import { useClientAudioStreams } from '../../../features/audio-streams/hooks/queries'
import type { ClientAudioStream } from '../../../features/audio-streams/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'

type AudioStreamsColumnKey = 'id' | 'icon' | 'name' | 'category'

const COLUMN_KEYS: readonly AudioStreamsColumnKey[] = ['id', 'icon', 'name', 'category']

const DEFAULT_COLUMN_WIDTHS: Record<AudioStreamsColumnKey, number> = {
  id: 110,
  icon: 90,
  name: 600,
  category: 390,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.audioStreams.columnWidths'

/**
 * The client's read-only active audio streams catalogue: four columns, search by name and
 * name/category sorting. No status, type, source, EPG or write controls.
 */
export default function AudioStreamsPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()

  const table = useServerTable<ClientAudioStream, ClientAudioStreamSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category'],
    pageSize: AUDIO_STREAMS_PAGE_SIZE,
  })

  const streamsQuery = useClientAudioStreams(table.query)
  const { data: streams, loadError, loading } = tableResults(streamsQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<AudioStreamsColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const resizer = (key: AudioStreamsColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('audioStreams.resizeColumn', { column: t(`audioStreams.columns.${key}`) }))

  const columns: TableColumnsType<ClientAudioStream> = [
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
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('clientContent.titles.audioStreams')}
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
          <ResetColumnWidths
            label={t('audioStreams.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ClientAudioStream, ClientAudioStreamSortField>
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
