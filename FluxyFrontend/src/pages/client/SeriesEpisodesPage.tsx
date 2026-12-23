import { useNavigate, useParams } from 'react-router-dom'
import { Alert, Button, Card, Skeleton, Space } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { ArrowLeftOutlined } from '@ant-design/icons'
import { EPISODES_PAGE_SIZE } from '../../features/series/api'
import type { ClientEpisodeSortField } from '../../features/series/api'
import { useClientEpisodes, useClientSeriesDetail } from '../../features/series/hooks/queries'
import type { ClientEpisode } from '../../features/series/types'
import { clientSeriesPath } from '../../features/client-dashboard/links'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { hinted } from '../../utils/hinted'
import { messageForError } from '../../utils/http'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { idCell, textCell } from '../../utils/tableCells'
import { tableResults } from '../../utils/tableResults'

type EpisodeColumnKey = 'id' | 'season' | 'episode' | 'name'

const COLUMN_KEYS: readonly EpisodeColumnKey[] = ['id', 'season', 'episode', 'name']

const DEFAULT_COLUMN_WIDTHS: Record<EpisodeColumnKey, number> = {
  id: 110,
  season: 120,
  episode: 120,
  name: 840,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.seriesEpisodes.columnWidths'

/**
 * The active episodes of one active series, read-only and at a child address with no menu
 * item. The title stays visible in loading, inactive/missing and failed states; the parent
 * detail is fetched first and its `series_not_found` refusal is shown as an alert under the
 * title. No season/status/type filters, no actions and no write controls.
 */
export default function SeriesEpisodesPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()
  const { id } = useParams()
  const seriesId = id ?? ''

  const table = useServerTable<ClientEpisode, ClientEpisodeSortField>({
    defaultSort: { by: 'season', order: 'asc' },
    sortFields: ['season', 'episode', 'name'],
    pageSize: EPISODES_PAGE_SIZE,
  })

  const seriesQuery = useClientSeriesDetail(seriesId || undefined)
  const parentActive = seriesQuery.isSuccess && seriesQuery.data !== undefined
  const episodesQuery = useClientEpisodes(seriesId || undefined, table.query, parentActive)
  const { data: episodes, loadError, loading } = tableResults(episodesQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<EpisodeColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''
  const backPath = clientSeriesPath(area)
  const title = seriesQuery.data
    ? t('clientContent.seriesEpisodes.titleWithName', { name: seriesQuery.data.name })
    : t('clientContent.seriesEpisodes.title')

  const resizer = (key: EpisodeColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('seriesEpisodes.resizeColumn', { column: t(`seriesEpisodes.columns.${key}`) }))

  const columns: TableColumnsType<ClientEpisode> = [
    {
      title: t('seriesEpisodes.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('seriesEpisodes.columns.season'),
      dataIndex: 'seasonNumber',
      key: 'season',
      width: widths.season,
      sorter: true,
      sortOrder: table.orderOf('season'),
      align: 'center',
      onHeaderCell: () => resizer('season'),
    },
    {
      title: t('seriesEpisodes.columns.episode'),
      dataIndex: 'episodeNumber',
      key: 'episode',
      width: widths.episode,
      sorter: true,
      sortOrder: table.orderOf('episode'),
      align: 'center',
      onHeaderCell: () => resizer('episode'),
    },
    {
      title: t('seriesEpisodes.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      sorter: true,
      sortOrder: table.orderOf('name'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: textCell,
    },
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={title}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          {hinted(
            t('seriesEpisodes.backToSeries'),
            <Button
              icon={<ArrowLeftOutlined />}
              aria-label={t('seriesEpisodes.backToSeries')}
              href={backPath}
              onClick={(event) => {
                event.preventDefault()
                navigate(backPath)
              }}
            />,
          )}
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="clientContent.seriesEpisodes.searchLabel"
            placeholderKey="clientContent.seriesEpisodes.searchPlaceholder"
            width={180}
          />
          <ResetColumnWidths
            label={t('seriesEpisodes.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      {seriesQuery.isPending ? (
        <Skeleton active paragraph={{ rows: 4 }} />
      ) : seriesQuery.isError ? (
        <Alert
          type="error"
          showIcon
          message={messageForError(seriesQuery.error)}
          action={
            <Button
              size="small"
              loading={seriesQuery.isFetching}
              onClick={() => void seriesQuery.refetch()}
            >
              {t('actions.retry')}
            </Button>
          }
        />
      ) : (
        <ServerTable<ClientEpisode, ClientEpisodeSortField>
          table={table}
          columns={columns}
          rows={episodes?.items ?? []}
          total={episodes?.total ?? 0}
          loading={loading}
          loadError={loadError}
          onRetry={() => void episodesQuery.refetch()}
          tableWidth={tableWidth}
          emptyText={t(filtered ? 'seriesEpisodes.noMatches' : 'seriesEpisodes.empty')}
          showTotal={(total, [from, to]) => t('seriesEpisodes.range', { from, to, total })}
        />
      )}
    </Card>
  )
}
