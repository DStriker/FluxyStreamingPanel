import { useMemo } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { Button, Card, Select, Space, Tag } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { ArrowLeftOutlined } from '@ant-design/icons'
import { EPISODES_PAGE_SIZE } from '../../features/series/api'
import type { EpisodeSortField } from '../../features/series/api'
import { useResellerEpisodes, useResellerSeriesDetail } from '../../features/series/hooks/queries'
import type {
  EpisodeStatus,
  EpisodeType,
  ResellerEpisode,
} from '../../features/series/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { hinted } from '../../utils/hinted'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { dashedCell, idCell, textCell } from '../../utils/tableCells'
import { tableResults } from '../../utils/tableResults'
import { enumParam, withFilter } from '../../utils/tableParams'

/** The seven read-only columns, in the order they are drawn. */
type EpisodeColumnKey =
  | 'id'
  | 'season'
  | 'episode'
  | 'name'
  | 'status'
  | 'releaseDate'
  | 'rating'

const COLUMN_KEYS: readonly EpisodeColumnKey[] = [
  'id',
  'season',
  'episode',
  'name',
  'status',
  'releaseDate',
  'rating',
]

/** The width each column starts at; the name takes the rest of the 1190 total. */
const FIXED_COLUMN_WIDTHS = {
  id: 80,
  season: 120,
  episode: 90,
  status: 140,
  releaseDate: 110,
  rating: 110,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<EpisodeColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.seriesEpisodes.columnWidths'

const STATUSES: EpisodeStatus[] = ['Active', 'Inactive']
const TYPES: EpisodeType[] = ['Relay', 'Redirect']

interface SeriesEpisodesPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The episodes of one series as the reseller reads them: a read-only table at an address
 * the sidebar deliberately does not offer.
 *
 * The page heading names the series once its detail answers; until then, and when the series
 * is missing or the read fails, the same card keeps the generic "Series episodes" title
 * visible above the alert. Paging, search, the season/status/type filters and sorting live
 * in the address. There is no selection, no bulk menu, no row actions and no add/edit/delete
 * control - the reseller catalogue is read-only.
 */
export default function SeriesEpisodesPage(_props: SeriesEpisodesPageProps) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()
  const { id } = useParams()
  const seriesId = id ?? ''
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<ResellerEpisode, EpisodeSortField>({
    defaultSort: { by: 'season', order: 'asc' },
    sortFields: ['season', 'episode', 'name', 'status', 'type', 'releaseDate', 'rating'],
    pageSize: EPISODES_PAGE_SIZE,
  })

  const rawSeason = searchParams.get('seasonNumber') ?? ''
  const seasonFilter = /^[1-9]\d{0,2}$/.test(rawSeason) ? Number(rawSeason) : null
  const statusFilter = enumParam(searchParams, 'status', STATUSES)
  const typeFilter = enumParam(searchParams, 'type', TYPES)

  const seriesQuery = useResellerSeriesDetail(seriesId || undefined)
  const episodesQuery = useResellerEpisodes(seriesId || undefined, {
    ...table.query,
    seasonNumber: seasonFilter,
    status: statusFilter,
    type: typeFilter,
  })
  const { data: episodes, loadError, loading } = tableResults(episodesQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<EpisodeColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''
  const backPath = `${area}/series`
  const title = seriesQuery.data?.name
    ? t('seriesEpisodes.title', { name: seriesQuery.data.name })
    : t('resellerContent.seriesEpisodes.title')

  const chooseSeason = (value: string | undefined) =>
    setSearchParams(withFilter(searchParams, 'seasonNumber', value), { replace: true })

  const chooseStatus = (value: EpisodeStatus | undefined) =>
    setSearchParams(withFilter(searchParams, 'status', value), { replace: true })

  const chooseType = (value: EpisodeType | undefined) =>
    setSearchParams(withFilter(searchParams, 'type', value), { replace: true })

  const resizer = (key: EpisodeColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('seriesEpisodes.resizeColumn', { column: t(`seriesEpisodes.columns.${key}`) }))

  const columns: TableColumnsType<ResellerEpisode> = [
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
    {
      title: t('seriesEpisodes.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: widths.status,
      sorter: true,
      sortOrder: table.orderOf('status'),
      onHeaderCell: () => resizer('status'),
      render: (value: EpisodeStatus, episode: ResellerEpisode) => (
        <Space direction="vertical" size={0}>
          <Tag color={value === 'Active' ? 'green' : 'default'} style={{ marginInlineEnd: 0 }}>
            {t(`series.statuses.${value}`)}
          </Tag>
          <span style={{ fontSize: 12, opacity: 0.65 }}>
            {t(`seriesEpisodes.types.${episode.type}`)}
          </span>
        </Space>
      ),
    },
    {
      title: t('seriesEpisodes.columns.releaseDate'),
      dataIndex: 'releaseDate',
      key: 'releaseDate',
      width: widths.releaseDate,
      sorter: true,
      sortOrder: table.orderOf('releaseDate'),
      onHeaderCell: () => resizer('releaseDate'),
      render: dashedCell,
    },
    {
      title: t('seriesEpisodes.columns.rating'),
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

  const seasonOptions = useMemo(() => {
    const count = seriesQuery.data?.seasonsCount ?? 0

    return Array.from({ length: count }, (_, index) => {
      const season = index + 1

      return { value: String(season), label: t('seriesEpisodes.seasonOption', { season }) }
    })
  }, [seriesQuery.data?.seasonsCount, t])

  const statusOptions = useMemo(
    () => STATUSES.map((status) => ({ value: status, label: t(`series.statuses.${status}`) })),
    [t],
  )

  const typeOptions = useMemo(
    () => TYPES.map((type) => ({ value: type, label: t(`seriesEpisodes.types.${type}`) })),
    [t],
  )

  const filtered = Boolean(table.query.search || seasonFilter || statusFilter || typeFilter)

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
            labelKey="resellerContent.seriesEpisodes.searchLabel"
            placeholderKey="resellerContent.seriesEpisodes.searchPlaceholder"
            width={180}
          />
          <Select
            allowClear
            aria-label={t('seriesEpisodes.columns.season')}
            style={{ width: 140 }}
            value={seasonFilter === null ? undefined : String(seasonFilter)}
            options={seasonOptions}
            placeholder={t('seriesEpisodes.filterAnySeason')}
            onChange={chooseSeason}
          />
          <Select
            allowClear
            aria-label={t('seriesEpisodes.columns.status')}
            style={{ width: 125 }}
            value={statusFilter ?? undefined}
            options={statusOptions}
            placeholder={t('seriesEpisodes.filterAnyStatus')}
            onChange={chooseStatus}
          />
          <Select
            allowClear
            aria-label={t('seriesEpisodes.columns.type')}
            style={{ width: 140 }}
            value={typeFilter ?? undefined}
            options={typeOptions}
            placeholder={t('seriesEpisodes.filterAnyType')}
            onChange={chooseType}
          />
          <ResetColumnWidths
            label={t('seriesEpisodes.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ResellerEpisode, EpisodeSortField>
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
    </Card>
  )
}
