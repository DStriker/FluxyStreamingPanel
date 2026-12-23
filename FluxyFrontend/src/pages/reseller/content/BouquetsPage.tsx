import { useNavigate } from 'react-router-dom'
import { Alert, Button, Card, Space, Table } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { UnorderedListOutlined } from '@ant-design/icons'
import { useResellerBouquets } from '../../../features/bouquets/hooks/queries'
import type { Bouquet } from '../../../features/bouquets/types'
import {
  ResetColumnWidths,
  ResizableHeaderCell,
  RowActions,
} from '../../../components/table'
import type { ResizableHeaderCellProps, RowAction } from '../../../components/table'
import { useColumnWidths } from '../../../hooks/table'
import { areaForRole } from '../../../utils/session'
import { useSession } from '../../../utils/sessionContext'
import { tableResults } from '../../../utils/tableResults'
import { textCell } from '../../../utils/tableCells'

/** The six columns, in the order they are drawn. */
type BouquetColumnKey =
  | 'name'
  | 'videoStreams'
  | 'audioStreams'
  | 'videoOnDemand'
  | 'series'
  | 'actions'

const COLUMN_KEYS: readonly BouquetColumnKey[] = [
  'name',
  'videoStreams',
  'audioStreams',
  'videoOnDemand',
  'series',
  'actions',
]

/** The width each column starts at; the name takes the rest of the 1190 total. */
const FIXED_COLUMN_WIDTHS = {
  videoStreams: 140,
  audioStreams: 140,
  videoOnDemand: 150,
  series: 120,
}

/** Wide enough for the actions header in both languages as well as the one row icon. */
const ACTIONS_WIDTH = 110
const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<BouquetColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH -
    Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0) -
    ACTIONS_WIDTH,
  actions: ACTIONS_WIDTH,
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.bouquets.columnWidths'

interface BouquetsPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's read-only packages page.
 *
 * The list is unpaged and arrives in the server's own order. There is no drag-and-drop, no
 * rename, no delete and no selection; the only row action opens the bouquet's contents
 * read-only view.
 */
export default function BouquetsPage(_props: BouquetsPageProps) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()

  const bouquetsQuery = useResellerBouquets()
  const { data: bouquets, loadError, loading } = tableResults(bouquetsQuery)
  const items = bouquets?.items ?? []

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<BouquetColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''

  const resizer = (key: BouquetColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('resellerContent.resizeColumn', { column: t(`bouquets.columns.${key}`) }))

  const columns: TableColumnsType<Bouquet> = [
    {
      title: t('bouquets.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: textCell,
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
    {
      title: t('bouquets.columns.actions'),
      key: 'actions',
      width: widths.actions,
      onHeaderCell: () => resizer('actions'),
      render: (_, bouquet) => {
        const actions: RowAction[] = [
          {
            key: 'contents',
            label: t('resellerContent.actions.contents'),
            icon: <UnorderedListOutlined />,
            onClick: () =>
              navigate(`${area}/bouquets/${encodeURIComponent(bouquet.id)}/content`),
          },
        ]

        return <RowActions actions={actions} />
      },
    },
  ]

  return (
    <Card
      className="page-card"
      title={t('resellerContent.titles.bouquets')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <ResetColumnWidths
            label={t('resellerContent.resetWidths')}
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
        <Table<Bouquet>
          rowKey="id"
          columns={columns}
          dataSource={items}
          loading={loading}
          components={{ header: { cell: ResizableHeaderCell } }}
          tableLayout="fixed"
          scroll={{ x: tableWidth }}
          pagination={false}
          locale={{ emptyText: t('bouquets.emptyList') }}
        />
      )}
    </Card>
  )
}
