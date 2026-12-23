import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Card, Space, Tag, Tooltip } from 'antd'
import type { TableColumnsType } from 'antd'
import { TARIFF_PLAN_PAGE_SIZE } from '../../features/tariff-plans/api'
import { formatTariffPlanDuration } from '../../features/tariff-plans/durationText'
import { useClientTariffPlans } from '../../features/tariff-plans/hooks/queries'
import type { ClientTariffPlan } from '../../features/tariff-plans/types'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { tableResults } from '../../utils/tableResults'

type ClientPlanColumnKey = 'name' | 'duration' | 'services' | 'connections' | 'bouquets'

const COLUMN_KEYS: readonly ClientPlanColumnKey[] = [
  'name',
  'duration',
  'services',
  'connections',
  'bouquets',
]

const DEFAULT_COLUMN_WIDTHS: Record<ClientPlanColumnKey, number> = {
  name: 330,
  duration: 150,
  services: 260,
  connections: 150,
  bouquets: 300,
}

const COLUMN_WIDTHS_KEY = 'fluxy.client.tariffPlans.columnWidths'

/**
 * The tariff plans available to the client's current account group: read-only, name-sorted,
 * no cost, no group/internal fields, no actions and no add button.
 */
export default function TariffPlansPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()

  const table = useServerTable<ClientTariffPlan, 'name'>({
    defaultSort: { by: 'name', order: 'asc' },
    sortFields: ['name'],
    pageSize: TARIFF_PLAN_PAGE_SIZE,
  })

  const plansQuery = useClientTariffPlans({
    ...table.query,
    sortBy: 'name',
  })
  const { data: plans, loadError, loading } = tableResults(plansQuery)

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ClientPlanColumnKey>({
      keys: COLUMN_KEYS,
      defaults: DEFAULT_COLUMN_WIDTHS,
      storageKey: COLUMN_WIDTHS_KEY,
    })

  const resizer = (key: ClientPlanColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('tariffPlans.resizeColumn', { column: t(`tariffPlans.columns.${key}`) }))

  const nameCell = (name: string, plan: ClientTariffPlan): ReactNode => (
    <Space size={6}>
      <Tooltip title={name}>
        <span
          style={{
            overflow: 'hidden',
            textOverflow: 'ellipsis',
            whiteSpace: 'nowrap',
            maxWidth: Math.max(widths.name - 150, 60),
          }}
        >
          {name}
        </span>
      </Tooltip>
      {plan.isTrial && <Tag color="gold">{t('tariffPlans.trialBadge')}</Tag>}
    </Space>
  )

  const servicesCell = (plan: ClientTariffPlan): ReactNode => {
    const delivery: ReactNode[] = []
    if (plan.supportsM3u) delivery.push(<Tag key="m3u">{t('tariffPlans.delivery.m3u')}</Tag>)
    if (plan.supportsMag) delivery.push(<Tag key="mag">{t('tariffPlans.delivery.mag')}</Tag>)
    if (plan.supportsEnigma2) {
      delivery.push(<Tag key="enigma2">{t('tariffPlans.delivery.enigma2')}</Tag>)
    }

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

  const columns: TableColumnsType<ClientTariffPlan> = [
    {
      title: t('tariffPlans.columns.name'),
      dataIndex: 'name',
      key: 'name',
      width: widths.name,
      sorter: true,
      sortOrder: table.orderOf('name'),
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('name'),
      render: nameCell,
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
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('bouquets'),
      render: (names: string[]) => {
        const text = names.join(' · ')

        return text ? (
          <Tooltip title={text}>
            <span>{text}</span>
          </Tooltip>
        ) : (
          '—'
        )
      },
    },
  ]

  const filtered = Boolean(table.query.search)

  return (
    <Card
      className="page-card"
      title={t('clientTariffPlans.title')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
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
      <ServerTable<ClientTariffPlan, 'name'>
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
