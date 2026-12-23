import { useTranslation } from 'react-i18next'
import { Card, Image, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { VIDEO_ON_DEMAND_PAGE_SIZE } from '../../../features/video-on-demand/api'
import type { ClientVideoOnDemandSortField } from '../../../features/video-on-demand/api'
import { useClientVideoOnDemand } from '../../../features/video-on-demand/hooks/queries'
import type { ClientVideoOnDemand } from '../../../features/video-on-demand/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'

type VodColumnKey = 'id' | 'poster' | 'name' | 'category'

const COLUMN_KEYS: readonly VodColumnKey[] = ['id', 'poster', 'name', 'category']

const DEFAULT_COLUMN_WIDTHS: Record<VodColumnKey, number> = {
  id: 110,
  poster: 100,
  name: 560,
  category: 420,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.videoOnDemand.columnWidths'

/**
 * The client's read-only active on-demand catalogue: four columns, search by name and
 * name/category sorting. No status, type, source, metadata, play or write controls.
 */
export default function VideoOnDemandPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()

  const table = useServerTable<ClientVideoOnDemand, ClientVideoOnDemandSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category'],
    pageSize: VIDEO_ON_DEMAND_PAGE_SIZE,
  })

  const videosQuery = useClientVideoOnDemand(table.query)
  const { data: videos, loadError, loading } = tableResults(videosQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<VodColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const resizer = (key: VodColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('videoOnDemand.resizeColumn', { column: t(`videoOnDemand.columns.${key}`) }))

  const columns: TableColumnsType<ClientVideoOnDemand> = [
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
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('clientContent.titles.videoOnDemand')}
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
          <ResetColumnWidths
            label={t('videoOnDemand.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ClientVideoOnDemand, ClientVideoOnDemandSortField>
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
