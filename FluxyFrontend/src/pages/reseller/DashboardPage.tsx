import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Alert, Button, Card, Col, Empty, Flex, List, Row, Statistic, Tag, Typography } from 'antd'
import {
  ApiOutlined,
  CreditCardOutlined,
  PauseCircleOutlined,
  ReloadOutlined,
  TeamOutlined,
  WalletOutlined,
} from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { activityTone } from '../../features/reseller-dashboard/activityTone'
import { expiryText } from '../../features/reseller-dashboard/expiryText'
import { useResellerDashboard } from '../../features/reseller-dashboard/hooks/queries'
import { separatorsOf } from '../../features/reseller-dashboard/separators'
import type { ResellerDashboardSubscriptionItem } from '../../features/reseller-dashboard/types'
import { useProfile } from '../../features/profile/hooks/queries'
import { formatTimestamp } from '../../utils/dateFormat'
import { hinted } from '../../utils/hinted'
import { messageForError } from '../../utils/http'

/** How often the snapshot is re-read while the toggle is on, in milliseconds. */
const AUTO_REFRESH_MS = 30_000

/**
 * The status tag's colour, the same mapping the subscriptions table draws with: it describes
 * a state rather than ranking the rows, so `active` is green and a lapsed row is red. The
 * preview only ever carries `active` today, but the tag reads the value it is given.
 */
const STATUS_COLOR: Record<ResellerDashboardSubscriptionItem['status'], string> = {
  active: 'green',
  trial: 'gold',
  blocked: 'red',
  expired: 'red',
}

/**
 * The reseller's dashboard: one read of `GET /reseller/dashboard` drawn as four counters and
 * the two short previews beneath them - the account's latest events and the subscriptions
 * that expire soonest.
 *
 * It is the reseller's own screen and has nothing to do with the client/reseller placeholder
 * at `pages/account/DashboardPage` or with the administrator's `pages/admin/DashboardPage`;
 * only the **frame** is shared with the admin one - a card-less heading row, a KPI row and a
 * state switch - and the two are separate files on purpose, because neither may import the
 * other's feature: this page reads `features/reseller-dashboard` and nothing else.
 *
 * ## The six states, none of them conflated
 *
 * 1. **First load** - four skeleton KPI cards and two skeleton list cards. No zeros are
 *    drawn, because a zero is a claim and nothing has arrived to support one.
 * 2. **Refreshing** - the values stay, the toggle shows its spinner and the "Updated at"
 *    text dims. A re-read never blanks a number the visitor is reading.
 * 3. **Read failed with nothing to show** - the page is the error alert and its Retry
 *    button; the KPI row is not drawn, because there are no numbers to draw.
 * 4. **Refresh failed over existing values** - the values stay under a slim warning that
 *    names the moment they came from, with the same Retry. The screen is stale, not empty.
 * 5. **Both lists empty** - each card draws its own empty state under the counters, which are
 *    real: a reseller with no subscriptions has four true zeros.
 * 6. **Ready** - counters and both lists filled.
 *
 * ## Refresh
 *
 * Auto refresh is on by default at 30 seconds, and it is the `ConnectionLogsPage` pattern the
 * admin dashboard already uses: a `useRef` holds `refetch` and a `useEffect` holds the
 * interval, so the timer is not restarted by every answer. No `refetchInterval` and no
 * per-page query settings - the shared client's defaults stay what they are.
 */
export default function DashboardPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()

  const dashboardQuery = useResellerDashboard()
  const data = dashboardQuery.data
  const loadError = dashboardQuery.isError ? messageForError(dashboardQuery.error) : null

  /**
   * The account's own zone, read through the shared profile query and **deduplicated** with
   * the header by React Query's key: the header already asks for it to draw the credit chip,
   * so this page adds no request - only the zone to a date formatter.
   */
  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? undefined

  /**
   * `resolvedLanguage` rather than `language`, for the reason every date formatter in this
   * tree gives: a requested language with no bundle falls back to English while `language`
   * still reports the one nobody is being shown.
   */
  const locale = i18n.resolvedLanguage ?? i18n.language

  /**
   * The separators this language groups and prints numbers with. antd's own defaults are
   * English, so a Russian page would otherwise print `1,234` and `0.0`.
   */
  const { group: groupSeparator, decimal: decimalSeparator } = separatorsOf(locale)

  const clockFormatter = new Intl.DateTimeFormat(locale, {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  })

  /** The wall-clock reading of a timestamp, or an empty string when there is none. */
  const clockOf = (timestamp: number): string => {
    const date = new Date(timestamp)
    return Number.isNaN(date.getTime()) ? '' : clockFormatter.format(date)
  }

  /** Whether the toggle re-reads the snapshot. On by default; pausing is one press. */
  const [autoRefresh, setAutoRefresh] = useState(true)

  /**
   * The timer that keeps the snapshot honest.
   *
   * The ref rather than the query in the dependency array is the point: `refetch` is a new
   * function whenever the answer changes, so naming it there would restart the interval
   * after every re-read.
   */
  const refreshRef = useRef<() => void>(() => {})

  useEffect(() => {
    refreshRef.current = () => {
      void dashboardQuery.refetch()
    }
  })

  useEffect(() => {
    if (!autoRefresh) return

    const timer = setInterval(() => refreshRef.current(), AUTO_REFRESH_MS)

    return () => clearInterval(timer)
  }, [autoRefresh])

  /**
   * The moment the numbers on screen came from - the query's own `dataUpdatedAt`, which is
   * when this browser received them, not the server's `generatedAt` (that one is the moment
   * the snapshot was built).
   */
  const updatedAt = data ? clockOf(dashboardQuery.dataUpdatedAt) : ''

  /**
   * What the auto-refresh button says: its action and the interval, because the control is
   * icon-only and this string is its whole accessible name and its tooltip.
   */
  const refreshTip = `${t(autoRefresh ? 'resellerDashboard.pauseRefresh' : 'resellerDashboard.resumeRefresh')} (${t('resellerDashboard.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  /**
   * A KPI label with its own glyph, for the title of a `Statistic`.
   *
   * The icon belongs to the label, not to the number: it is the first child of the title node
   * rather than `Statistic`'s `prefix`, which sits beside the value. It is `aria-hidden` because
   * the label is the whole accessible name and a decorative glyph must not join it, and it takes
   * no colour or size of its own so the surrounding typography carries it. The inline end margin
   * is a plain style rather than a `Space`, which would put a second flex layout inside a 147 px
   * card on a 320 px phone.
   */
  const kpiLabel = (label: string, icon: ReactNode) => (
    <>
      <span aria-hidden style={{ marginInlineEnd: 4 }}>
        {icon}
      </span>
      {label}
    </>
  )

  /**
   * A KPI card. No link: a reseller has no page to drill into these counts from. The glyph is
   * part of the title, as the admin dashboard draws it, so the count keeps a whole row of its own.
   */
  const kpiCard = (options: { label: string; value: number; icon: ReactNode }) => (
    <Col xs={12} sm={12} md={12} lg={6} key={options.label}>
      <Card style={{ height: '100%' }}>
        <Statistic
          title={kpiLabel(options.label, options.icon)}
          value={options.value}
          loading={dashboardQuery.isPending}
          // The title may be long in either language; antd's typography base sets
          // `word-break: break-word`, which splits a word mid-syllable in a narrow card on a
          // phone. Wrapping between words is what the label needs.
          styles={{
            title: { fontSize: 12, wordBreak: 'normal' },
            content: { fontVariantNumeric: 'tabular-nums' },
          }}
          groupSeparator={groupSeparator}
          decimalSeparator={decimalSeparator}
        />
      </Card>
    </Col>
  )

  const retry = (
    <Button
      size="small"
      loading={dashboardQuery.isFetching}
      onClick={() => void dashboardQuery.refetch()}
    >
      {t('resellerDashboard.retry')}
    </Button>
  )

  return (
    <div>
      {/* The heading row is above the state switch on purpose: the address names the page
          even while its data is missing, which is the page-title rule, kept structurally
          without an outer card (the one ordered exception, shared with the admin dashboard).
          Both halves sit on one row while they fit, and `wrap` drops the toolbar under the
          heading on a phone instead of squeezing either half. */}
      <Flex justify="space-between" align="center" gap={12} wrap style={{ marginBottom: 16 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          {t('resellerDashboard.title')}
        </Typography.Title>
        <Flex align="center" gap={8}>
          {hinted(
            refreshTip,
            <Button
              icon={autoRefresh ? <PauseCircleOutlined /> : <ReloadOutlined />}
              aria-label={refreshTip}
              loading={dashboardQuery.isFetching}
              onClick={() => setAutoRefresh((current) => !current)}
            />,
          )}
          {updatedAt && (
            <Typography.Text
              type="secondary"
              // The timestamp dims while a re-read is in flight: the values under it are
              // still the old ones, and the line is what says so before the new answer lands.
              style={{ opacity: dashboardQuery.isFetching ? 0.5 : 1 }}
            >
              {t('resellerDashboard.updatedAt', { time: updatedAt })}
            </Typography.Text>
          )}
        </Flex>
      </Flex>

      {loadError && !data ? (
        <Alert
          type="error"
          showIcon
          message={t('resellerDashboard.readFailed')}
          description={loadError}
          action={retry}
        />
      ) : (
        <>
          {/* The stale banner sits above the values it describes, because the values are
              real and must stay: hiding them would throw away the last truth the screen has. */}
          {loadError && data && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              message={t('resellerDashboard.stale', { time: updatedAt })}
              action={retry}
            />
          )}

          <Row gutter={[16, 16]}>
            {dashboardQuery.isPending ? (
              // First load: four skeleton cards, no numbers at all. `Statistic`'s own
              // `loading` would draw the same thing, but a whole-card skeleton also reserves
              // the title line, which is where the zeros would otherwise appear.
              Array.from({ length: 4 }, (_, index) => (
                <Col xs={12} sm={12} md={12} lg={6} key={index}>
                  <Card loading style={{ height: '100%' }} />
                </Col>
              ))
            ) : (
              <>
                {kpiCard({
                  label: t('resellerDashboard.kpis.activeConnections'),
                  value: data?.activeConnections ?? 0,
                  icon: <ApiOutlined />,
                })}
                {kpiCard({
                  label: t('resellerDashboard.kpis.usersWithActiveConnections'),
                  value: data?.usersWithActiveConnections ?? 0,
                  icon: <TeamOutlined />,
                })}
                {kpiCard({
                  label: t('resellerDashboard.kpis.activeSubscriptions'),
                  value: data?.activeSubscriptions ?? 0,
                  icon: <CreditCardOutlined />,
                })}
                {kpiCard({
                  label: t('resellerDashboard.kpis.credits'),
                  value: data?.credits ?? 0,
                  icon: <WalletOutlined />,
                })}
              </>
            )}
          </Row>

          <Row gutter={[16, 16]} style={{ marginTop: 16 }}>
            <Col xs={24} xl={12}>
              <Card
                title={t('resellerDashboard.activity.title')}
                style={{ height: '100%' }}
                loading={dashboardQuery.isPending}
              >
                <List
                  size="small"
                  rowKey="id"
                  dataSource={data?.activity ?? []}
                  locale={{
                    emptyText: (
                      <Empty
                        image={Empty.PRESENTED_IMAGE_SIMPLE}
                        description={t('resellerDashboard.activity.empty')}
                      />
                    ),
                  }}
                  renderItem={(row) => (
                    <List.Item
                      key={row.id}
                      extra={
                        <Typography.Text type="secondary" style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
                          {formatTimestamp(row.createdAt, locale, timeZone)}
                        </Typography.Text>
                      }
                    >
                      <Flex align="center" gap={8} wrap>
                        {/* The tag's colour is the attempt's outcome, not the event's kind:
                            the same wire name appears both green and red. Its label is the
                            vocabulary the admin log already translates. */}
                        <Tag color={activityTone(row)} style={{ marginInlineEnd: 0 }}>
                          {t(`userLogs.types.${row.recordType}`)}
                        </Tag>
                        <Typography.Text>{row.description}</Typography.Text>
                      </Flex>
                    </List.Item>
                  )}
                />
              </Card>
            </Col>

            <Col xs={24} xl={12}>
              <Card
                title={t('resellerDashboard.subscriptions.title')}
                style={{ height: '100%' }}
                loading={dashboardQuery.isPending}
              >
                <List
                  size="small"
                  rowKey="id"
                  dataSource={data?.subscriptions ?? []}
                  locale={{
                    emptyText: (
                      <Empty
                        image={Empty.PRESENTED_IMAGE_SIMPLE}
                        description={t('resellerDashboard.subscriptions.empty')}
                      />
                    ),
                  }}
                  renderItem={(row) => (
                    <List.Item
                      key={row.id}
                      extra={
                        <Typography.Text type="secondary" style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
                          {expiryText(
                            row.expireAt,
                            t('resellerDashboard.subscriptions.neverExpires'),
                            locale,
                            timeZone,
                          )}
                        </Typography.Text>
                      }
                    >
                      <Flex align="center" gap={8} wrap>
                        <Typography.Text strong>{row.ownerUsername}</Typography.Text>
                        {/* The status tag reuses the subscriptions table's own labels and
                            colours - one vocabulary for one fact. */}
                        <Tag color={STATUS_COLOR[row.status]} style={{ marginInlineEnd: 0 }}>
                          {t(`subscriptions.statuses.${row.status}`)}
                        </Tag>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {row.activeConnectionCount} /{' '}
                          {row.maxConnections === null
                            ? t('resellerDashboard.subscriptions.unlimited')
                            : row.maxConnections}
                        </Typography.Text>
                      </Flex>
                    </List.Item>
                  )}
                />
              </Card>
            </Col>
          </Row>
        </>
      )}
    </div>
  )
}
