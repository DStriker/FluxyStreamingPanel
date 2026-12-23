import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { Alert, Button, Card, Space, Table, Tabs } from 'antd'
import type { TableColumnsType } from 'antd'
import { useTranslation } from 'react-i18next'
import { ArrowLeftOutlined } from '@ant-design/icons'
import { CONTENT_TYPE_TABS } from '../../features/bouquets/api'
import type { ContentTypeParam } from '../../features/bouquets/api'
import { useResellerBouquetContent, useResellerBouquets } from '../../features/bouquets/hooks/queries'
import type { BouquetMember } from '../../features/bouquets/types'
import {
  ResetColumnWidths,
  ResizableHeaderCell,
} from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths } from '../../hooks/table'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'
import { tableResults } from '../../utils/tableResults'
import { idCell, textCell } from '../../utils/tableCells'
import { BOUQUET_CONTENT_TAB_KEYS, bouquetTabFromParams, withBouquetTab } from './content/bouquetTabs'

/** The three read-only member columns, in the order they are drawn. */
type BouquetMemberColumnKey = 'id' | 'name' | 'category'

const COLUMN_KEYS: readonly BouquetMemberColumnKey[] = ['id', 'name', 'category']

/** The width each fixed member column starts at; the name takes the rest of the 1190 total. */
const FIXED_COLUMN_WIDTHS = {
  id: 120,
  category: 300,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<BouquetMemberColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name: TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.content.bouquetMembers.columnWidths'

interface BouquetContentPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * What one package holds of one kind, read-only.
 *
 * The bouquet table's row action opens this address with no menu item beside it. The card
 * names the package once the list answers; until then, and when the package is missing or
 * a read fails, the same card keeps the generic title visible above the alert. The four
 * kinds are tabs whose active kind lives in `?tab=` and only the active kind's read is made.
 * Every tab draws the member table alone - no selection, no row actions, no catalogue list,
 * no transfer, no save or discard.
 */
export default function BouquetContentPage(_props: BouquetContentPageProps) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()
  const { id = '' } = useParams()
  const [searchParams, setSearchParams] = useSearchParams()
  const activeTab = bouquetTabFromParams(searchParams)

  const bouquetsQuery = useResellerBouquets()
  const bouquet = bouquetsQuery.data?.items.find((entry) => entry.id === id)

  const contentQuery = useResellerBouquetContent(id, activeTab)
  const { data: content, loadError, loading } = tableResults(contentQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<BouquetMemberColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const area = session ? areaForRole(session.role) : ''
  const backPath = `${area}/bouquets`
  const title = bouquet
    ? t('bouquets.content.title', { name: bouquet.name })
    : t('resellerContent.bouquetContent.title')

  const chooseTab = (key: string) => {
    if (!(BOUQUET_CONTENT_TAB_KEYS as readonly string[]).includes(key)) return

    setSearchParams(withBouquetTab(key as ContentTypeParam), { replace: true })
  }

  const resizer = (key: BouquetMemberColumnKey): ResizableHeaderCellProps =>
    handleFor(
      key,
      t('resellerContent.resizeColumn', { column: t(`resellerContent.bouquetContent.columns.${key}`) }),
    )

  const columns: TableColumnsType<BouquetMember> = [
    {
      title: t('resellerContent.bouquetContent.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('resellerContent.bouquetContent.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: textCell,
    },
    {
      title: t('resellerContent.bouquetContent.columns.category'),
      dataIndex: 'categoryName',
      key: 'category',
      width: widths.category,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('category'),
      render: textCell,
    },
  ]

  const members: BouquetMember[] = content?.members ?? []

  const memberTable = loadError ? (
    <Alert
      type="error"
      showIcon
      message={loadError}
      action={
        <Button size="small" onClick={() => void contentQuery.refetch()} loading={loading}>
          {t('actions.retry')}
        </Button>
      }
    />
  ) : (
    <Table<BouquetMember>
      rowKey="id"
      columns={columns}
      dataSource={members}
      loading={loading}
      components={{ header: { cell: ResizableHeaderCell } }}
      tableLayout="fixed"
      scroll={{ x: tableWidth }}
      pagination={false}
      locale={{ emptyText: t('bouquets.content.emptyMembers') }}
    />
  )

  const items = CONTENT_TYPE_TABS.map((type) => ({
    key: type,
    label: t(`bouquets.content.tabs.${type}`),
    children: type === activeTab ? memberTable : null,
  }))

  return (
    <Card
      className="page-card"
      title={title}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <Button
            icon={<ArrowLeftOutlined />}
            aria-label={t('bouquets.content.back')}
            href={backPath}
            onClick={(event) => {
              event.preventDefault()
              navigate(backPath)
            }}
          >
            {t('bouquets.content.back')}
          </Button>
          <ResetColumnWidths
            label={t('resellerContent.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <Tabs activeKey={activeTab} onChange={chooseTab} items={items} />
    </Card>
  )
}
