import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Alert, Button, Card, Space, Table, Tooltip } from 'antd'
import type { TableColumnsType } from 'antd'
import { useClientBouquets } from '../../../features/bouquets/hooks/queries'
import type { ClientBouquet } from '../../../features/bouquets/types'
import {
  ResetColumnWidths,
  ResizableHeaderCell,
} from '../../../components/table'
import type { ResizableHeaderCellProps } from '../../../components/table'
import { useColumnWidths } from '../../../hooks/table'
import { tableResults } from '../../../utils/tableResults'
import { distributeWidths, MIN_COLUMN_WIDTH } from '../../../utils/tableWidths'

type BouquetColumnKey = 'name' | 'videoStreams' | 'audioStreams' | 'videoOnDemand' | 'series'

const COLUMN_KEYS: readonly BouquetColumnKey[] = [
  'name',
  'videoStreams',
  'audioStreams',
  'videoOnDemand',
  'series',
]

const DEFAULT_COLUMN_WIDTHS: Record<BouquetColumnKey, number> = {
  name: 350,
  videoStreams: 210,
  audioStreams: 210,
  videoOnDemand: 210,
  series: 210,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.content.bouquets.columnWidths'

const useMeasuredLayoutEffect = typeof window === 'undefined' ? useEffect : useLayoutEffect

/**
 * The client's read-only bouquets catalogue: unpaged, no search, no content child and no
 * actions. The counts are active-only, as the server answers. The name column is ellipsis-
 * squeezable and the table is fitted to its card box on the same floor rule the server tables
 * use, so the last count column stays visible at 1440 and the table scrolls only on phones.
 */
export default function BouquetsPage(_props: { sectionKey: string }) {
  const { t } = useTranslation()

  const bouquetsQuery = useClientBouquets()
  const { data: bouquets, loadError, loading } = tableResults(bouquetsQuery)
  const items = bouquets?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<BouquetColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const boxRef = useRef<HTMLDivElement>(null)
  const [boxWidth, setBoxWidth] = useState<number | null>(null)

  useMeasuredLayoutEffect(() => {
    const element = boxRef.current
    if (!element) return

    const measure = () => setBoxWidth(element.clientWidth)
    measure()

    if (typeof ResizeObserver === 'undefined') return
    const observer = new ResizeObserver(measure)
    observer.observe(element)
    return () => observer.disconnect()
  }, [])

  const resizer = (key: BouquetColumnKey): ResizableHeaderCellProps =>
    handleFor(
      key,
      t('clientContent.bouquets.resizeColumn', { column: t(`bouquets.columns.${key}`) }),
    )

  const columns: TableColumnsType<ClientBouquet> = [
    {
      title: t('bouquets.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: (name: string) => (
        <Tooltip title={name}>
          <span>{name}</span>
        </Tooltip>
      ),
    },
    {
      title: t('bouquets.columns.videoStreams'),
      dataIndex: 'videoStreamCount',
      key: 'videoStreams',
      width: widths.videoStreams,
      align: 'center',
      onHeaderCell: () => resizer('videoStreams'),
    },
    {
      title: t('bouquets.columns.audioStreams'),
      dataIndex: 'audioStreamCount',
      key: 'audioStreams',
      width: widths.audioStreams,
      align: 'center',
      onHeaderCell: () => resizer('audioStreams'),
    },
    {
      title: t('bouquets.columns.videoOnDemand'),
      dataIndex: 'videoOnDemandCount',
      key: 'videoOnDemand',
      width: widths.videoOnDemand,
      align: 'center',
      onHeaderCell: () => resizer('videoOnDemand'),
    },
    {
      title: t('bouquets.columns.series'),
      dataIndex: 'seriesCount',
      key: 'series',
      width: widths.series,
      align: 'center',
      onHeaderCell: () => resizer('series'),
    },
  ]

  // Fit the ellipsis-squeezable name column into the measured card box, keeping the four count
  // columns fixed and the floor at MIN_COLUMN_WIDTH so a phone gets a scrolling table rather
  // than unreadable slivers.
  const squeezable = columns
    .map((column, index) => ({ column, index }))
    .filter(({ column }) => column.ellipsis !== undefined && typeof column.width === 'number')
  const squeezableWidth = squeezable.reduce(
    (sum, { column }) => sum + (column.width as number),
    0,
  )
  const fixedWidth = tableWidth - squeezableWidth
  const minimum = fixedWidth + squeezable.length * MIN_COLUMN_WIDTH
  const target = boxWidth === null ? tableWidth : Math.max(boxWidth, minimum)
  const fitted = distributeWidths(
    squeezable.map(({ column }) => column.width as number),
    target - fixedWidth,
    MIN_COLUMN_WIDTH,
  )
  const fittedColumns = columns.map((column, index) => {
    const position = squeezable.findIndex((entry) => entry.index === index)
    return position === -1 ? column : { ...column, width: fitted[position] }
  })
  const fittedWidth = fittedColumns.reduce(
    (sum, column) => sum + (typeof column.width === 'number' ? column.width : 0),
    0,
  )

  return (
    <Card
      className="page-card"
      title={t('clientContent.titles.bouquets')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <ResetColumnWidths
            label={t('clientContent.bouquets.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      {loadError ? (
        <Alert
          type="error"
          showIcon
          message={loadError}
          action={
            <Button size="small" onClick={() => void bouquetsQuery.refetch()} loading={loading}>
              {t('actions.retry')}
            </Button>
          }
        />
      ) : (
        <div ref={boxRef} style={{ width: '100%' }}>
          <Table<ClientBouquet>
            rowKey="id"
            columns={fittedColumns}
            dataSource={items}
            loading={loading}
            components={{ header: { cell: ResizableHeaderCell } }}
            tableLayout="fixed"
            scroll={{ x: fittedWidth }}
            pagination={false}
            locale={{ emptyText: t('bouquets.emptyList') }}
          />
        </div>
      )}
    </Card>
  )
}
