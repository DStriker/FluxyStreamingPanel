import { useMemo } from 'react'
import { Alert, Button, Space, Spin, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type { PlayerApiProgramme } from '../types'
import {
  formatProgrammeRange,
  isArchiveEligible,
  orderProgrammes,
} from '../epg'

interface EpgPaneProps {
  programmes: PlayerApiProgramme[]
  loading: boolean
  error: boolean
  onRetry: () => void
  timeZone: string | null
  locale: string
  nowMs: number
  archiveAvailable: boolean
  currentProgrammeId: string | null
  hasStream: boolean
  blocked: boolean
  emptyKey: string
  onPlayProgramme: (programme: PlayerApiProgramme) => void
}

/**
 * The player's right pane: the full EPG of the selected channel, formatted in the server's
 * timezone, with the current row highlighted and ended archive-eligible rows offering
 * archive playback.
 */
export default function EpgPane({
  programmes,
  loading,
  error,
  onRetry,
  timeZone,
  locale,
  nowMs,
  archiveAvailable,
  currentProgrammeId,
  hasStream,
  blocked,
  emptyKey,
  onPlayProgramme,
}: EpgPaneProps) {
  const { t } = useTranslation()
  const ordered = useMemo(() => orderProgrammes(programmes), [programmes])

  return (
    <section className="player-pane player-epg-pane" aria-label={t('player.epgTitle')}>
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Typography.Title level={5} style={{ margin: 0 }}>
          {t('player.epgTitle')}
        </Typography.Title>
        {blocked ? (
          <Typography.Text type="secondary">{t('player.subscriptionUnavailable')}</Typography.Text>
        ) : !hasStream ? (
          <Typography.Text type="secondary">{t(emptyKey)}</Typography.Text>
        ) : loading ? (
          <div className="player-pane-loading">
            <Spin />
          </div>
        ) : error ? (
          <Alert
            type="error"
            showIcon
            title={t('player.errors.epgLoadFailed')}
            action={
              <Button size="small" onClick={onRetry}>
                {t('actions.retry')}
              </Button>
            }
          />
        ) : ordered.length === 0 ? (
          <Typography.Text type="secondary">{t('player.epgEmpty')}</Typography.Text>
        ) : (
          <div className="player-epg-list">
            {ordered.map((programme) => {
              const current = programme.id === currentProgrammeId
              const archiveEligible = isArchiveEligible(programme, nowMs, archiveAvailable)

              return (
                <div
                  key={programme.id}
                  className={`player-epg-row${current ? ' player-epg-row--current' : ''}`}
                >
                  <div className="player-epg-row__head">
                    <Typography.Text strong>
                      {formatProgrammeRange(
                        programme.start_date,
                        programme.end_date,
                        timeZone,
                        locale,
                      )}
                    </Typography.Text>
                    {current && <Tag color="processing">{t('player.epgNow')}</Tag>}
                  </div>
                  <Typography.Text strong>{programme.title}</Typography.Text>
                  {programme.description && (
                    <Typography.Paragraph type="secondary" style={{ margin: 0 }}>
                      {programme.description}
                    </Typography.Paragraph>
                  )}
                  {archiveEligible && (
                    <Button size="small" onClick={() => onPlayProgramme(programme)}>
                      {t('player.archive.play')}
                    </Button>
                  )}
                </div>
              )
            })}
          </div>
        )}
      </Space>
    </section>
  )
}
