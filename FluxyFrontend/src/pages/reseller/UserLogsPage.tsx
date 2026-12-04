import { Card, DatePicker, Select, Space, Tag } from 'antd'
import type { TableColumnsType } from 'antd'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import type { UserLogSortField } from '../../features/user-logs/api'
import { USER_LOGS_PAGE_SIZE } from '../../features/user-logs/api'
import type { ResellerUserLogRow, UserLogRecordType } from '../../features/user-logs/types'
import { USER_LOG_RECORD_TYPES } from '../../features/user-logs/recordTypes'
import { recordTone } from '../../features/user-logs/recordTone'
import {
  RESELLER_COLUMN_KEYS,
  RESELLER_COLUMN_WIDTHS_KEY,
  RESELLER_DEFAULT_COLUMN_WIDTHS,
  sortFieldOf,
} from '../../features/user-logs/layout'
import type { ResellerUserLogColumnKey } from '../../features/user-logs/layout'
import {
  DATE_FROM_KEY,
  DATE_TO_KEY,
  NO_DATE_RANGE,
  dateRangeParams,
  rangeFromPicker,
  rangePickerValue,
} from '../../features/user-logs/dateRange'
import { useResellerUserLogs } from '../../features/user-logs/hooks/queries'
import { useProfile } from '../../features/profile/hooks/queries'
import ConnectionNetworkCell from '../../features/connection-logs/components/ConnectionNetworkCell'
import { ResetColumnWidths, ServerTable, TableSearch } from '../../components/table'
import type { ResizableHeaderCellProps } from '../../components/table'
import { useColumnWidths, useServerTable } from '../../hooks/table'
import { formatDay, formatTimestamp } from '../../utils/dateFormat'
import { listParam, withFilter, withFilterList } from '../../utils/tableParams'
import { tableResults } from '../../utils/tableResults'
import { textCell } from '../../utils/tableCells'

/** One option of the event-type picker, and one filter tag's label. */
interface Option {
  value: string
  label: string
}

/**
 * The reseller's own audit history: every attempt the account on the token performed.
 *
 * It is the admin user log minus the user cell and the identity and network filters, because
 * the subject is the account on the token - there is no other account to name and nothing for
 * those filters to narrow. The event-type filter stays: it is a property of an event rather
 * than of another account. The network cell is drawn **read-only** (`onFilter` is omitted),
 * because this endpoint takes no `ip`/`country`/`isp` filter to write.
 *
 * The screen is read-only: no clear command, no confirm dialog, no auto-refresh toggle. Every
 * parameter lives in the address: the shared five `useServerTable` reads, the repeated
 * `recordTypes` and the two date bounds. The range is the one control too wide for the card
 * head, so it has a row of its own in the card body; the event-type picker is a bounded
 * multi-select and sits in the head beside the search and the width reset, the admin journal's
 * composition. `user-logs-card` is what keeps the title readable beside that wider head.
 */
export default function UserLogsPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()

  const table = useServerTable<ResellerUserLogRow, UserLogSortField>({
    defaultSort: { by: 'createdAt', order: 'desc' },
    // Both are columns of the log row; the username the admin screen resolves is not part of
    // this answer, so the table offers two sortable headers and no more.
    sortFields: ['createdAt', 'recordType'],
    sortFieldOf: (columnKey) => sortFieldOf(columnKey),
    pageSize: USER_LOGS_PAGE_SIZE,
  })

  const recordTypes = listParam<UserLogRecordType>(
    searchParams,
    'recordTypes',
    USER_LOG_RECORD_TYPES,
  )
  const dateRange = dateRangeParams(searchParams, DATE_FROM_KEY, DATE_TO_KEY)

  const logsQuery = useResellerUserLogs({
    ...table.query,
    recordTypes,
    dateFrom: dateRange.from,
    dateTo: dateRange.to,
  })
  const { data: logs, loadError, loading } = tableResults(logsQuery)

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const locale = i18n.resolvedLanguage ?? i18n.language

  /**
   * The ten record types' words, one literal `t()` per wire value - written as a `Record`
   * over the union so the picker's membership and the label's spelling come from one list,
   * and a type added to the vocabulary is a compile error here rather than an option with no
   * text. The keys are literal so `probe:i18n` can see all ten.
   */
  const typeLabelOf: Record<UserLogRecordType, string> = {
    registration_submit: t('userLogs.types.registration_submit'),
    registration_confirm: t('userLogs.types.registration_confirm'),
    login: t('userLogs.types.login'),
    password_reset_request: t('userLogs.types.password_reset_request'),
    password_reset_confirm: t('userLogs.types.password_reset_confirm'),
    username_change: t('userLogs.types.username_change'),
    email_change: t('userLogs.types.email_change'),
    password_change: t('userLogs.types.password_change'),
    login_guard_change: t('userLogs.types.login_guard_change'),
    logout: t('userLogs.types.logout'),
  }

  /** The ten record types, each with the words this screen speaks for it. */
  const typeOptions: Option[] = USER_LOG_RECORD_TYPES.map((type) => ({
    value: type,
    label: typeLabelOf[type],
  }))

  const { widths, tableWidth, atDefaults, reset, resizer: handleFor } =
    useColumnWidths<ResellerUserLogColumnKey>({
      keys: RESELLER_COLUMN_KEYS,
      defaults: RESELLER_DEFAULT_COLUMN_WIDTHS,
      storageKey: RESELLER_COLUMN_WIDTHS_KEY,
    })

  /** Writes one repeated filter: the whole selection in one navigation. */
  const chooseList = (key: string, values: string[]) =>
    setSearchParams(withFilterList(searchParams, key, values), { replace: true })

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

  const resizer = (key: ResellerUserLogColumnKey): ResizableHeaderCellProps =>
    handleFor(key, t('userLogs.resizeColumn', { column: t(`userLogs.columns.${key}`) }))

  /** The record-type cell: a tag coloured by the attempt's outcome. */
  const typeCell = (row: ResellerUserLogRow) => (
    <Tag color={recordTone(row)} style={{ marginInlineEnd: 0 }}>
      {typeLabelOf[row.recordType]}
    </Tag>
  )

  const columns: TableColumnsType<ResellerUserLogRow> = [
    {
      // Both a column of the row and the endpoint's second sort field: the record type is
      // stored, so ordering by it orders the list rather than the page on screen.
      title: t('userLogs.columns.recordType'),
      dataIndex: 'recordType',
      key: 'recordType',
      width: widths.recordType,
      sorter: true,
      sortOrder: table.orderOf('recordType'),
      onHeaderCell: () => resizer('recordType'),
      render: (_, row) => typeCell(row),
    },
    {
      // The stored sentence, whole: it is the auditable record and the text the search box
      // matches. No row is ever cut without its tooltip, and the column is the wide one.
      title: t('userLogs.columns.description'),
      dataIndex: 'description',
      key: 'description',
      width: widths.description,
      ellipsis: { showTitle: false },
      onHeaderCell: () => resizer('description'),
      render: textCell,
    },
    {
      // The shared network cell, read-only here: this endpoint takes no network filter, so a
      // fact with no filter to write is drawn as plain text rather than as a control that
      // would do nothing.
      title: t('userLogs.columns.network'),
      key: 'network',
      width: widths.network,
      onHeaderCell: () => resizer('network'),
      render: (_, row) => <ConnectionNetworkCell log={row} locale={locale} />,
    },
    {
      title: t('userLogs.columns.createdAt'),
      dataIndex: 'createdAt',
      key: 'createdAt',
      width: widths.createdAt,
      sorter: true,
      sortOrder: table.orderOf('createdAt'),
      onHeaderCell: () => resizer('createdAt'),
      render: (value: string) => formatTimestamp(value, locale, timeZone),
    },
  ]

  const typeTagLabels = recordTypes.map((type) => typeLabelOf[type])

  /**
   * Every active filter as a closable tag, in a fixed order: the range first, then the event
   * type. The search is not a tag - its own box is where it is read and cleared. The range is
   * one control over two parameters, so its tag clears both sides in one write.
   */
  const activeFilters: { key: string; label: string; clear?: () => void }[] = []

  if (dateRange.from || dateRange.to) {
    const from = formatDay(dateRange.from, locale, timeZone)
    const to = formatDay(dateRange.to, locale, timeZone)

    const label = from && to
      ? t('userLogs.filters.dateRange', { from, to })
      : from
        ? t('userLogs.filters.dateRangeFrom', { from })
        : t('userLogs.filters.dateRangeTo', { to })

    activeFilters.push({
      key: 'dateRange',
      label,
      clear: () => chooseRange(null),
    })
  }

  if (recordTypes.length > 0) {
    activeFilters.push({
      key: 'recordTypes',
      label: t('userLogs.filters.recordType', { value: typeTagLabels.join(', ') }),
    })
  }

  const filtered = Boolean(table.query.search) || activeFilters.length > 0

  return (
    <Card
      className="page-card user-logs-card"
      title={t('userLogs.title')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Space wrap>
          <TableSearch
            value={table.searchText}
            onChange={table.setSearchText}
            onSearch={table.applySearch}
            labelKey="userLogs.searchLabel"
            placeholderKey="userLogs.searchPlaceholder"
            width={170}
          />
          {/* The event-type filter, in the head beside the search as the admin journal draws
              it: it is a bounded multi-select, not the long range control. The picker writes
              the whole selection through `withFilterList` so the address carries
              `?recordTypes=a&recordTypes=b` rather than a comma-joined value. */}
          <Select
            allowClear
            showSearch
            mode="multiple"
            aria-label={t('userLogs.filterAnyType')}
            style={{ width: 190 }}
            value={recordTypes}
            options={typeOptions}
            placeholder={t('userLogs.filterAnyType')}
            optionFilterProp="label"
            onChange={(value: string[]) => chooseList('recordTypes', value)}
          />
          <ResetColumnWidths
            label={t('userLogs.resetWidths')}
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
          aria-label={t('userLogs.filterDateRange')}
          style={{ width: 250 }}
          value={rangePickerValue(dateRange, timeZone)}
          placeholder={[t('userLogs.filterDateFrom'), t('userLogs.filterDateTo')]}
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

                if (filter.clear) {
                  filter.clear()
                  return
                }

                chooseList(filter.key, [])
              }}
            >
              {filter.label}
            </Tag>
          ))}
        </Space>
      )}

      <ServerTable<ResellerUserLogRow, UserLogSortField>
        table={table}
        columns={columns}
        rows={logs?.items ?? []}
        total={logs?.total ?? 0}
        loading={loading}
        loadError={loadError}
        onRetry={() => void logsQuery.refetch()}
        tableWidth={tableWidth}
        emptyText={t(filtered ? 'userLogs.noMatches' : 'userLogs.empty')}
        showTotal={(total, [from, to]) => t('userLogs.range', { from, to, total })}
      />
    </Card>
  )
}
