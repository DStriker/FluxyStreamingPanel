import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Card, Image, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { UnorderedListOutlined } from '@ant-design/icons'
import { SERIES_PAGE_SIZE } from '../../../features/series/api'
import type { ClientSeriesSortField } from '../../../features/series/api'
import { useClientSeries } from '../../../features/series/hooks/queries'
import type { ClientSeries } from '../../../features/series/types'
import { clientSeriesEpisodesPath } from '../../../features/client-dashboard/links'
import { ResetColumnWidths, RowActions, ServerTable, TableSearch } from '../../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../../components/table'
import { useColumnWidths, useServerTable } from '../../../hooks/table'
import { areaForRole } from '../../../utils/session'
import { useSession } from '../../../utils/sessionContext'
import { idCell, textCell } from '../../../utils/tableCells'
import { tableResults } from '../../../utils/tableResults'

type SeriesColumnKey = 'id' | 'poster' | 'name' | 'category' | 'actions'

const COLUMN_KEYS: readonly SeriesColumnKey[] = ['id', 'poster', 'name', 'category', 'actions']

const DEFAULT_COLUMN_WIDTHS: Record<SeriesColumnKey, number> = {
  id: 110,
  poster: 100,
  name: 500,
  category: 380,
  actions: 100,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.series.columnWidths'

/**
 * The client's read-only active series catalogue: four data columns and the one Episodes
 * navigation action. No status, counts, release date, rating or write controls.
 */
export default function SeriesPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()

  const table = useServerTable<ClientSeries, ClientSeriesSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'category'],
    pageSize: SERIES_PAGE_SIZE,
  })

  const seriesQuery = useClientSeries(table.query)
  const { data: series, loadError, loading } = tableResults(seriesQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<SeriesColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''

  const resizer = (key: SeriesColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('series.resizeColumn', { column: t(`series.columns.${key}`) }))

  const columns: TableColumnsType<ClientSeries> = [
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
            onClick: () => navigate(clientSeriesEpisodesPath(area, item.id)),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('clientContent.titles.series')}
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
          <ResetColumnWidths
            label={t('series.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ClientSeries, ClientSeriesSortField>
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
