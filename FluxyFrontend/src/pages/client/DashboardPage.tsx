import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useNavigate } from 'react-router-dom'
import { Alert, Button, Card, Col, Empty, Flex, List, Row, Space, Statistic, Tag, Tooltip, Typography } from 'antd'
import {
  ApiOutlined,
  CalendarOutlined,
  CreditCardOutlined,
  PauseCircleOutlined,
  ReloadOutlined,
  UnorderedListOutlined,
} from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { useClientDashboard } from '../../features/client-dashboard/hooks/queries'
import { relativeExpiry } from '../../features/client-dashboard/expiry'
import {
  clientConnectionLogsPath,
  clientLiveConnectionsPath,
  clientSubscriptionPath,
  clientSubscriptionsPath,
  clientSupportPath,
} from '../../features/client-dashboard/links'
import { separatorsOf } from '../../features/client-dashboard/separators'
import { clientStatusTone } from '../../features/client-dashboard/usable'
import type {
  ClientDashboardRecentConnection,
  ClientDashboardSubscription,
} from '../../features/client-dashboard/types'
import { useProfile } from '../../features/profile/hooks/queries'
import { formatTimestamp } from '../../utils/dateFormat'
import { hinted } from '../../utils/hinted'
import { messageForError } from '../../utils/http'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'

/** How often the snapshot is re-read while the toggle is on, in milliseconds. */
const AUTO_REFRESH_MS = 30_000

/**
 * The client's dashboard: the caller's own usable and total subscription figures, the live
 * connection count, the nearest expiry and the two short preview lists.
 *
 * The frame follows the ordered dashboard exception: a card-less heading row above the state
 * switch, so the title stays visible in loading, failed and empty states. There is no outer
 * page card. The page has no credits, owner, issuer, raw identifiers or credentials; every
 * link stays inside the client area.
 */
export default function DashboardPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()

  const dashboardQuery = useClientDashboard()
  const data = dashboardQuery.data
  const loadError = dashboardQuery.isError ? messageForError(dashboardQuery.error) : null

  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? undefined
  const locale = i18n.resolvedLanguage ?? i18n.language
  const { group: groupSeparator, decimal: decimalSeparator } = separatorsOf(locale)

  const area = session ? areaForRole(session.role) : ''
  const now = Date.now()

  const [autoRefresh, setAutoRefresh] = useState(true)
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

  const clockFormatter = new Intl.DateTimeFormat(locale, {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  })

  const updatedAt = data ? clockFormatter.format(new Date(dashboardQuery.dataUpdatedAt)) : ''
  const refreshTip = `${t(autoRefresh ? 'clientDashboard.pauseRefresh' : 'clientDashboard.resumeRefresh')} (${t('clientDashboard.autoRefreshHint', { seconds: AUTO_REFRESH_MS / 1000 })})`

  const expiryLabel = (expireAt: string | null): string => {
    if (expireAt === null) return t('subscriptions.neverExpires')

    return relativeExpiry(expireAt, now, locale) ?? formatTimestamp(expireAt, locale, timeZone)
  }

  const kpiLabel = (label: string, icon: ReactNode, path: string, enabled: boolean) => {
    const content = (
      <>
        <span aria-hidden style={{ marginInlineEnd: 4 }}>
          {icon}
        </span>
        {label}
      </>
    )

    return enabled ? (
      <Typography.Link
        onClick={() => navigate(path)}
        style={{ fontSize: 12, wordBreak: 'normal' }}
      >
        {content}
      </Typography.Link>
    ) : (
      <span style={{ fontSize: 12, wordBreak: 'normal' }}>{content}</span>
    )
  }

  const kpiCard = (options: {
    key: string
    label: string
    value: string | number
    icon: ReactNode
    path?: string
  }) => (
    <Col xs={12} sm={12} md={12} lg={6} key={options.key}>
      <Card style={{ height: '100%' }}>
        <Statistic
          title={kpiLabel(options.label, options.icon, options.path ?? '', Boolean(options.path))}
          value={options.value}
          loading={dashboardQuery.isPending}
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
      {t('clientDashboard.retry')}
    </Button>
  )

  const emptySupport = (message: string) => (
    <Space direction="vertical" size={4} align="center">
      <span>{message}</span>
      <Typography.Link onClick={() => navigate(clientSupportPath(area))}>
        {t('clientDashboard.supportLink')}
      </Typography.Link>
    </Space>
  )

  const subscriptionRow = (row: ClientDashboardSubscription) => (
    <List.Item
      key={row.id}
      extra={
        <Space direction="vertical" size={2} align="end">
          <Tooltip title={row.expireAt ? formatTimestamp(row.expireAt, locale, timeZone) : undefined}>
            <Typography.Text type="secondary" style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
              {expiryLabel(row.expireAt)}
            </Typography.Text>
          </Tooltip>
          <Space size={8}>
            <Typography.Link
              style={{ fontSize: 12 }}
              onClick={() => navigate(clientSubscriptionPath(area, row.id))}
            >
              {t('clientDashboard.subscriptions.settings')}
            </Typography.Link>
            <Typography.Link
              style={{ fontSize: 12 }}
              onClick={() => navigate(clientLiveConnectionsPath(area, row.id))}
            >
              {t('clientDashboard.subscriptions.logs')}
            </Typography.Link>
          </Space>
        </Space>
      }
    >
      <Flex align="center" gap={8} wrap>
        <span style={{ fontWeight: 500 }}>
          {row.tariffPlanName ?? t('subscriptions.noPlan')}
        </span>
        <Tag color={clientStatusTone(row.status)} style={{ marginInlineEnd: 0 }}>
          {t(`subscriptions.statuses.${row.status}`)}
        </Tag>
        {row.services.map((service) => (
          <Tag key={service} style={{ marginInlineEnd: 0 }}>
            {t(`subscriptions.services.${service}`)}
          </Tag>
        ))}
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {row.activeConnectionCount} /{' '}
          {row.maxConnections === null
            ? t('subscriptions.unlimited')
            : row.maxConnections}
        </Typography.Text>
      </Flex>
    </List.Item>
  )

  const recentRow = (row: ClientDashboardRecentConnection) => (
    <List.Item
      key={row.id}
      extra={
        <Space direction="vertical" size={2} align="end">
          <Typography.Text type="secondary" style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
            {formatTimestamp(row.startedAt, locale, timeZone)}
          </Typography.Text>
          {row.endedAt === null ? (
            <Tag color="processing" style={{ marginInlineEnd: 0 }}>
              {t('connectionLogs.live')}
            </Tag>
          ) : (
            <Typography.Text type="secondary" style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
              {formatTimestamp(row.endedAt, locale, timeZone)}
            </Typography.Text>
          )}
        </Space>
      }
    >
      <Flex align="center" gap={8} wrap>
        <Tag style={{ marginInlineEnd: 0 }}>{t(`connectionLogs.kinds.${row.streamKind}`)}</Tag>
        {row.streamTitle === null ? (
          <span>—</span>
        ) : (
          <Typography.Link
            onClick={() => navigate(clientConnectionLogsPath(area, row.subscriptionId))}
          >
            {row.streamTitle}
          </Typography.Link>
        )}
      </Flex>
    </List.Item>
  )

  return (
    <div>
      <Flex justify="space-between" align="center" gap={12} wrap style={{ marginBottom: 16 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          {t('clientDashboard.title')}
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
              style={{ opacity: dashboardQuery.isFetching ? 0.5 : 1 }}
            >
              {t('clientDashboard.updatedAt', { time: updatedAt })}
            </Typography.Text>
          )}
        </Flex>
      </Flex>

      {loadError && !data ? (
        <Alert
          type="error"
          showIcon
          message={t('clientDashboard.readFailed')}
          description={loadError}
          action={retry}
        />
      ) : (
        <>
          {loadError && data && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              message={t('clientDashboard.stale', { time: updatedAt })}
              action={retry}
            />
          )}

          <Row gutter={[16, 16]}>
            {dashboardQuery.isPending ? (
              Array.from({ length: 4 }, (_, index) => (
                <Col xs={12} sm={12} md={12} lg={6} key={index}>
                  <Card loading style={{ height: '100%' }} />
                </Col>
              ))
            ) : (
              <>
                {kpiCard({
                  key: 'usable',
                  label: t('clientDashboard.kpis.usableSubscriptions'),
                  value: data?.usableSubscriptions ?? 0,
                  icon: <CreditCardOutlined />,
                  path: clientSubscriptionsPath(area),
                })}
                {kpiCard({
                  key: 'connections',
                  label: t('clientDashboard.kpis.activeConnections'),
                  value: data?.activeConnections ?? 0,
                  icon: <ApiOutlined />,
                  path: clientLiveConnectionsPath(area),
                })}
                {kpiCard({
                  key: 'nearest',
                  label: t('clientDashboard.kpis.nearestExpiry'),
                  value:
                    data?.nearestExpiryAt === null || data?.nearestExpiryAt === undefined
                      ? t('clientDashboard.kpis.noExpiry')
                      : expiryLabel(data.nearestExpiryAt),
                  icon: <CalendarOutlined />,
                  path: clientSubscriptionsPath(area),
                })}
                {kpiCard({
                  key: 'total',
                  label: t('clientDashboard.kpis.totalSubscriptions'),
                  value: data?.totalSubscriptions ?? 0,
                  icon: <UnorderedListOutlined />,
                  path: clientSubscriptionsPath(area),
                })}
              </>
            )}
          </Row>

          <Row gutter={[16, 16]} style={{ marginTop: 16 }}>
            <Col xs={24} xl={12}>
              <Card
                title={t('clientDashboard.subscriptions.title')}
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
                        description={emptySupport(t('clientDashboard.subscriptions.empty'))}
                      />
                    ),
                  }}
                  renderItem={subscriptionRow}
                />
              </Card>
            </Col>

            <Col xs={24} xl={12}>
              <Card
                title={t('clientDashboard.recent.title')}
                style={{ height: '100%' }}
                loading={dashboardQuery.isPending}
              >
                <List
                  size="small"
                  rowKey="id"
                  dataSource={data?.recentConnections ?? []}
                  locale={{
                    emptyText: (
                      <Empty
                        image={Empty.PRESENTED_IMAGE_SIMPLE}
                        description={emptySupport(t('clientDashboard.recent.empty'))}
                      />
                    ),
                  }}
                  renderItem={recentRow}
                />
              </Card>
            </Col>
          </Row>
        </>
      )}
    </div>
  )
}
