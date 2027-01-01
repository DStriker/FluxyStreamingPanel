import { Avatar, Alert, Button, Select, Space, Spin, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type { PlayerApiCategory, PlayerApiVideoStream } from '../types'
import { liveUnavailableReasonKey } from '../playability'

interface ChannelListProps {
  categories: PlayerApiCategory[]
  categoriesLoading: boolean
  categoriesError: boolean
  onRetryCategories: () => void
  categoryId: string | null
  onCategoryChange: (categoryId: string | null) => void
  streams: PlayerApiVideoStream[]
  streamsLoading: boolean
  streamsError: boolean
  onRetryStreams: () => void
  emptyKey: string
  page: number
  total: number
  pageSize: number
  onPageChange: (page: number) => void
  selectedStreamId: string | null
  onSelectStream: (stream: PlayerApiVideoStream) => void
  blocked: boolean
}

/**
 * The player's left pane: category selector, scrollable channel buttons with playable or
 * unavailable marks, and the local pager. Selecting an unavailable channel only changes the
 * selection; the stage decides what, if anything, may play.
 */
export default function ChannelList({
  categories,
  categoriesLoading,
  categoriesError,
  onRetryCategories,
  categoryId,
  onCategoryChange,
  streams,
  streamsLoading,
  streamsError,
  onRetryStreams,
  emptyKey,
  page,
  total,
  pageSize,
  onPageChange,
  selectedStreamId,
  onSelectStream,
  blocked,
}: ChannelListProps) {
  const { t } = useTranslation()
  const totalPages = Math.max(1, Math.ceil(total / Math.max(1, pageSize)))
  const currentPage = Math.min(Math.max(1, page), totalPages)

  return (
    <section className="player-pane player-channel-pane" aria-label={t('player.channelsTitle')}>
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Typography.Title level={5} style={{ margin: 0 }}>
          {t('player.channelsTitle')}
        </Typography.Title>
        <Select
          aria-label={t('player.categoryLabel')}
          style={{ width: '100%' }}
          value={categoryId ?? ''}
          disabled={blocked || categoriesLoading}
          options={[
            { value: '', label: t('player.categories.all') },
            ...categories.map((category) => ({ value: category.id, label: category.name })),
          ]}
          onChange={(value) => onCategoryChange(value ? value : null)}
        />
        {categoriesError && (
          <Alert
            type="error"
            showIcon
            title={t('player.errors.categoriesLoadFailed')}
            action={
              <Button size="small" onClick={onRetryCategories}>
                {t('actions.retry')}
              </Button>
            }
          />
        )}
        {blocked ? (
          <Alert type="info" showIcon title={t('player.subscriptionUnavailable')} />
        ) : streamsLoading ? (
          <div className="player-pane-loading">
            <Spin />
          </div>
        ) : streamsError ? (
          <Alert
            type="error"
            showIcon
            title={t('player.errors.channelsLoadFailed')}
            action={
              <Button size="small" onClick={onRetryStreams}>
                {t('actions.retry')}
              </Button>
            }
          />
        ) : streams.length === 0 ? (
          <Typography.Text type="secondary">{t(emptyKey)}</Typography.Text>
        ) : (
          <div className="player-channel-list">
            {streams.map((stream) => {
              const selected = stream.id === selectedStreamId
              const reasonKey = liveUnavailableReasonKey(stream)

              return (
                <Button
                  key={stream.id}
                  type={selected ? 'primary' : 'text'}
                  block
                  className={`player-channel${selected ? ' player-channel--selected' : ''}`}
                  title={reasonKey ? t(reasonKey) : stream.name}
                  onClick={() => onSelectStream(stream)}
                >
                  <span className="player-channel__body">
                    <Avatar
                      size={24}
                      shape="square"
                      src={stream.logo ?? undefined}
                      alt=""
                    >
                      {stream.name.slice(0, 1).toUpperCase()}
                    </Avatar>
                    <span className="player-channel__name">{stream.name}</span>
                    {reasonKey && (
                      <Tag color="warning" style={{ marginInlineEnd: 0 }}>
                        {t('player.notPlayable')}
                      </Tag>
                    )}
                  </span>
                </Button>
              )
            })}
          </div>
        )}
        {!blocked && streams.length > 0 && (
          <Space wrap size="small" className="player-channel-pager">
            <Button
              size="small"
              disabled={currentPage <= 1}
              onClick={() => onPageChange(currentPage - 1)}
            >
              {t('player.pager.previous')}
            </Button>
            <Typography.Text type="secondary">
              {t('player.pager.info', { page: currentPage, pages: totalPages, total })}
            </Typography.Text>
            <Button
              size="small"
              disabled={currentPage >= totalPages}
              onClick={() => onPageChange(currentPage + 1)}
            >
              {t('player.pager.next')}
            </Button>
          </Space>
        )}
      </Space>
    </section>
  )
}
