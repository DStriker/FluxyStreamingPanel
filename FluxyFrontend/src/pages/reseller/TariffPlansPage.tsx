import { useTranslation } from 'react-i18next'
import { Card, Space, Tag, Tooltip } from 'antd'
import type { ReactNode } from 'react'
import type { TableColumnsType } from 'antd'
import { TARIFF_PLAN_PAGE_SIZE } from '../../features/tariff-plans/api'
import type { TariffPlanSortField } from '../../features/tariff-plans/api'
import { formatTariffPlanDuration } from '../../features/tariff-plans/durationText'
import type { ResellerTariffPlan } from '../../features/tariff-plans/types'
import { useResellerTariffPlans } from '../../features/tariff-plans/hooks/queries'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { tableResults } from '../../utils/tableResults'
import { idCell } from '../../utils/tableCells'

/**
 * The seven columns the reseller plans table draws - the admin table minus the actions column.
 *
 * A plan is read-only on this role: the price list is what a plan may be sold at, and the reseller
 * picks one on the subscription form rather than shaping it. So there is no actions column, no add
 * button, no delete dialog, and no selection/bulk.
 */
type PlanColumnKey = 'id' | 'name' | 'cost' | 'duration' | 'services' | 'connections' | 'bouquets'

const COLUMN_KEYS: readonly PlanColumnKey[] = [
  'id',
  'name',
  'cost',
  'duration',
  'services',
  'connections',
  'bouquets',
]

/**
 * The width each column starts at. The fixed ones leave the name the rest of the **1190** total
 * every table here reaches; without an actions column the name keeps the room the admin table
 * gives edit/delete. The trial tag rides beside the name, costing the name and nothing else.
 */
const FIXED_COLUMN_WIDTHS = {
  id: 100,
  cost: 110,
  duration: 130,
  services: 190,
  connections: 130,
  bouquets: 170,
}

const TABLE_WIDTH = 1190

const DEFAULT_COLUMN_WIDTHS: Record<PlanColumnKey, number> = {
  ...FIXED_COLUMN_WIDTHS,
  name:
    TABLE_WIDTH - Object.values(FIXED_COLUMN_WIDTHS).reduce((sum, width) => sum + width, 0),
}

/** Where this table remembers the widths the visitor gave its columns. */
const COLUMN_WIDTHS_KEY = 'fluxy.reseller.tariffPlans.columnWidths'

/**
 * The reseller's tariff plans - the price list it may sell from, read-only.
 *
 * The admin plan table minus the write path: the same seven columns including cost, the same
 * search, paging and sorting and a width reset, but **no actions column, no add button and no
 * selection/bulk**. It calls `/reseller/tariff-plans`, not `/admin/tariff-plans` - the admin page
 * cannot be reused because its endpoint 403s a reseller while a probe still passes. The list the
 * server answers is the plans available to the caller's own group(s).
 */
export default function TariffPlansPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()

  const table = useServerTable<ResellerTariffPlan, TariffPlanSortField>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name', 'cost', 'createdAt'],
    pageSize: TARIFF_PLAN_PAGE_SIZE,
  })

  const plansQuery = useResellerTariffPlans(table.query)
  const { data: plans, loadError, loading } = tableResults(plansQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<PlanColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const resizer = (key: PlanColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('tariffPlans.resizeColumn', { column: t(`tariffPlans.columns.${key}`) }))

  const nameCell = (name: string, plan: ResellerTariffPlan): ReactNode => (
    <Space size={6}>
      <Tooltip title={name}>
        <span
          style={{
            overflow: 'hidden',
            textOverflow: 'ellipsis',
            whiteSpace: 'nowrap',
            maxWidth: Math.max(widths.name - 90, 40),
          }}
        >
          {name}
        </span>
      </Tooltip>
      {plan.isTrial && <Tag color="gold">{t('tariffPlans.trialBadge')}</Tag>}
    </Space>
  )

  const servicesCell = (plan: ResellerTariffPlan): ReactNode => {
    const delivery: ReactNode[] = []
    if (plan.supportsM3u) delivery.push(<Tag key="m3u">{t('tariffPlans.delivery.m3u')}</Tag>)
    if (plan.supportsMag) delivery.push(<Tag key="mag">{t('tariffPlans.delivery.mag')}</Tag>)
    if (plan.supportsEnigma2)
      delivery.push(<Tag key="enigma2">{t('tariffPlans.delivery.enigma2')}</Tag>)

    const formats: ReactNode[] = []
    if (plan.outputMpegTs) formats.push(<Tag key="mpegts">{t('tariffPlans.formats.mpegTs')}</Tag>)
    if (plan.outputHls) formats.push(<Tag key="hls">{t('tariffPlans.formats.hls')}</Tag>)

    return (
      <Space direction="vertical" size={2} style={{ lineHeight: 1.4 }}>
        <Space size={4} wrap>
          {delivery}
        </Space>
        <Space size={4} wrap style={{ opacity: 0.75 }}>
          {formats}
        </Space>
      </Space>
    )
  }

  const columns: TableColumnsType<ResellerTariffPlan> = [
    {
      title: t('tariffPlans.columns.id'),
      dataIndex: 'id',
      key: 'id',
      width: widths.id,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('id'),
      render: idCell,
    },
    {
      title: t('tariffPlans.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      sorter: true,
      sortOrder: table.orderOf('name'),
      onHeaderCell: () => resizer('name'),
      render: nameCell,
    },
    {
      title: t('tariffPlans.columns.cost'),
      dataIndex: 'cost',
      key: 'cost',
      width: widths.cost,
      sorter: true,
      sortOrder: table.orderOf('cost'),
      align: 'center',
      onHeaderCell: () => resizer('cost'),
      render: (cost: number) => cost,
    },
    {
      title: t('tariffPlans.columns.duration'),
      key: 'duration',
      width: widths.duration,
      align: 'center',
      onHeaderCell: () => resizer('duration'),
      render: (_, plan) =>
        formatTariffPlanDuration(plan.durationValue, plan.durationUnit, i18n.resolvedLanguage),
    },
    {
      title: t('tariffPlans.columns.services'),
      key: 'services',
      width: widths.services,
      onHeaderCell: () => resizer('services'),
      render: (_, plan) => servicesCell(plan),
    },
    {
      title: t('tariffPlans.columns.connections'),
      dataIndex: 'maxConnections',
      key: 'connections',
      width: widths.connections,
      align: 'center',
      onHeaderCell: () => resizer('connections'),
      render: (count: number) => count,
    },
    {
      title: t('tariffPlans.columns.bouquets'),
      dataIndex: 'bouquetNames',
      key: 'bouquets',
      width: widths.bouquets,
      onHeaderCell: () => resizer('bouquets'),
      render: (names: string[]) => names.join(' · ') || '—',
    },
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('tariffPlans.listTitle')}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="tariffPlans.searchLabel"
            placeholderKey="tariffPlans.searchPlaceholder"
            width={220}
          />
          <ResetColumnWidths
            label={t('tariffPlans.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      <ServerTable<ResellerTariffPlan, TariffPlanSortField>
        table={table}
        columns={columns}
        rows={plans?.items ?? []}
        total={plans?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void plansQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'tariffPlans.noMatches' : 'tariffPlans.empty')}
        showTotal={(total, [from, to]) => t('tariffPlans.range', { from, to, total })}
      />
    </Card>
  )
}
