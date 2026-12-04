import { Card, DatePicker, Space, Tag, Typography } from 'antd'
import type { TableColumnsType } from 'antd'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import type { CreditLogSortField } from '../../features/credit-logs/api'
import { CREDIT_LOGS_PAGE_SIZE } from '../../features/credit-logs/api'
import type { ResellerCreditLog } from '../../features/credit-logs/types'
import { creditLogTone } from '../../features/credit-logs/creditLogActor'
import {
  RESELLER_COLUMN_KEYS,
  RESELLER_COLUMN_WIDTHS_KEY,
  RESELLER_DEFAULT_COLUMN_WIDTHS,
  sortFieldOf,
} from '../../features/credit-logs/layout'
import type { ResellerCreditLogColumnKey } from '../../features/credit-logs/layout'
import {
  DATE_FROM_KEY,
  DATE_TO_KEY,
  NO_DATE_RANGE,
  dateRangeParams,
  rangeFromPicker,
  rangePickerValue,
} from '../../features/credit-logs/dateRange'
import { useResellerCreditLogs } from '../../features/credit-logs/hooks/queries'
import { useProfile } from '../../features/profile/hooks/queries'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { formatDay, formatTimestamp } from '../../utils/dateFormat'
import { withFilter } from '../../utils/tableParams'
import { tableResults } from '../../utils/tableResults'
import { textCell } from '../../utils/tableCells'

/**
 * The reseller's own credit history: the ledger lines that moved their balance.
 *
 * It is the admin credit log minus the two identity columns and the reseller picker, because
 * the subject is the account on the token - there is no other reseller to name and nothing
 * for an identity filter to narrow. The screen is **read-only**: the reseller does not issue
 * credit, so there is no picker, no clear command, no confirm dialog and no link off the row.
 *
 * Every parameter lives in the address: the shared five `useServerTable` reads and the two
 * date bounds. The date range is the one control too wide for the card head, so it is a row
 * of its own in the card body above its tag and the table - the placement `ConnectionLogsPage`
 * sets.
 */
export default function CreditLogsPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<ResellerCreditLog, CreditLogSortField>({
    defaultSort: { by: 'createdAt', order: 'desc' },
    // Both are columns of the ledger row. This answer carries no reseller name to order by,
    // so the table offers two sortable headers and no more.
    sortFields: ['createdAt', 'amount'],
    sortFieldOf: (columnKey) => sortFieldOf(columnKey),
    pageSize: CREDIT_LOGS_PAGE_SIZE,
  })

  const dateRange = dateRangeParams(searchParams, DATE_FROM_KEY, DATE_TO_KEY)

  const logsQuery = useResellerCreditLogs({
    ...table.query,
    dateFrom: dateRange.from,
    dateTo: dateRange.to,
  })
  const { data: logs, loadError, loading } = tableResults(logsQuery)

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const locale = i18n.resolvedLanguage ?? i18n.language

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ResellerCreditLogColumnKey>({
      keys: RESELLER_COLUMN_KEYS,
      defaults: RESELLER_DEFAULT_COLUMN_WIDTHS,
      storageKey: RESELLER_COLUMN_WIDTHS_KEY,
    })

  /**
   * Writes the whole date range in one navigation.
   *
   * The two bounds are one control over two parameters, so they are one write: two calls
   * would re-read the half-written range in between. The conversion to the account's zone
   * lives in the shared `dateRange` helper, so the picker's day and the printed day agree.
   */
  const chooseRange = (value: [Dayjs | null, Dayjs | null] | null) => {
    const range = value ? rangeFromPicker(value, timeZone) : NO_DATE_RANGE
    const withFrom = withFilter(searchParams, DATE_FROM_KEY, range.from)

    setSearchParams(withFilter(withFrom, DATE_TO_KEY, range.to), { replace: true })
  }

  const resizer = (key: ResellerCreditLogColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('creditLogs.resizeColumn', { column: t(`creditLogs.columns.${key}`) }))

  const columns: TableColumnsType<ResellerCreditLog> = [
    {
      // The amount is a signed delta, and the two colours mean "money in" and "money out or
      // nothing came in" - the same tone the admin table draws. The header is keyed `credits`
      // while the request says `amount`, the one mapping the layout module documents.
      title: t('creditLogs.columns.credits'),
      dataIndex: 'amount',
      key: 'credits',
      width: widths.credits,
      sorter: true,
      sortOrder: table.orderOf('amount'),
      onHeaderCell: () => resizer('credits'),
      render: (value: number) => (
        <Typography.Text type={creditLogTone(value)}>{value}</Typography.Text>
      ),
    },
    {
      // The stored sentence, whole: it is the auditable record and the text the search box
      // matches. No row is ever cut without its tooltip, and the column is the wide one.
      title: t('creditLogs.columns.description'),
      dataIndex: 'description',
      key: 'description',
      width: widths.description,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('description'),
      render: textCell,
    },
    {
      title: t('creditLogs.columns.createdAt'),
      dataIndex: 'createdAt',
      key: 'createdAt',
      width: widths.createdAt,
      sorter: true,
      sortOrder: table.orderOf('createdAt'),
      onHeaderCell: () => resizer('createdAt'),
      render: (value: string) => formatTimestamp(value, locale, timeZone),
    },
  ]

  /**
   * The range as one closable tag, because it is one control over two parameters and its tag
   * clears both sides in one write. A single-sided range names only the side that is set. The
   * search is not a tag - its own box is where it is read and cleared.
   */
  const activeFilters: { key: string; label: string; clear?: () => void }[] = []

  if (dateRange.from || dateRange.to) {
    const from = formatDay(dateRange.from, locale, timeZone)
    const to = formatDay(dateRange.to, locale, timeZone)

    const label = from && to
      ? t('creditLogs.filters.dateRange', { from, to })
      : from
        ? t('creditLogs.filters.dateRangeFrom', { from })
        : t('creditLogs.filters.dateRangeTo', { to })

    activeFilters.push({
      key: 'dateRange',
      label,
      clear: () => chooseRange(null),
    })
  }

  const filtered = Boolean(table.query.search) || activeFilters.length > 0

  return (
    <Card
      className="page-card"
      title={t('creditLogs.title')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="creditLogs.searchLabel"
            placeholderKey="creditLogs.searchPlaceholder"
            width={190}
          />
          <ResetColumnWidths
            label={t('creditLogs.resetWidths')}
            disabled={atDefaults}
            onClick={() => reset()}
          />
        </Space>
      }
    >
      {/* The date range is a row of its own, under the card head and above the tag row and the
          table: it is the one filter whose control is too wide to share the toolbar. The value
          is derived from the address rather than held in state, so an arriving link shows the
          range it carries. */}
      <div style={{ marginBottom: 12 }}>
        <DatePicker.RangePicker
          allowClear
          aria-label={t('creditLogs.filterDateRange')}
          style={{ width: 250 }}
          value={rangePickerValue(dateRange, timeZone)}
          placeholder={[t('creditLogs.filterDateFrom'), t('creditLogs.filterDateTo')]}
          onChange={(value) => chooseRange(value as [Dayjs | null, Dayjs | null] | null)}
        />
      </div>

      {activeFilters.length > 0 && (
        <Space wrap size={4} style={{ marginBottom: 12 }}>
          {activeFilters.map((filter) => (
            <Tag
              key={filter.key}
              closable
              onClose={(event) => {
                event.preventDefault()
                filter.clear?.()
              }}
            >
              {filter.label}
            </Tag>
          ))}
        </Space>
      )}

      <ServerTable<ResellerCreditLog, CreditLogSortField>
        table={table}
        columns={columns}
        rows={logs?.items ?? []}
        total={logs?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void logsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'creditLogs.noMatches' : 'creditLogs.empty')}
        showTotal={(total, [from, to]) => t('creditLogs.range', { from, to, total })}
      />
    </Card>
  )
}
