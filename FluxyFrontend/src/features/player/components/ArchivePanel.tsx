import { useMemo, useState } from 'react'
import { Button, DatePicker, Select, Space, Typography } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import {
  ARCHIVE_WINDOW_DURATIONS,
  validateArchiveWindow,
} from '../archive'

interface ArchivePanelProps {
  available: boolean
  reasonKey: string | null
  nowMs: number
  onPlay: (startIso: string, durationMinutes: number, label: string | null) => void
}

/**
 * The right pane's archive controls: a past start time and a 15/30/60-minute window, with
 * the disabled reason when the stream or browser cannot offer archive playback.
 */
export default function ArchivePanel({
  available,
  reasonKey,
  nowMs,
  onPlay,
}: ArchivePanelProps) {
  const { t } = useTranslation()
  const [startMs, setStartMs] = useState<number | null>(null)
  const [durationMinutes, setDurationMinutes] = useState<number>(
    ARCHIVE_WINDOW_DURATIONS[0],
  )

  const validation = useMemo(
    () => (startMs === null ? null : validateArchiveWindow(startMs, durationMinutes, nowMs)),
    [startMs, durationMinutes, nowMs],
  )
  const playable = available && startMs !== null && validation?.valid === true
  const durationOptions = ARCHIVE_WINDOW_DURATIONS.map((minutes) => ({
    value: minutes,
    label: t('player.archive.durationOption', { minutes }),
  }))

  return (
    <section className="player-pane player-archive-panel" aria-label={t('player.archive.title')}>
      <Space orientation="vertical" size="small" style={{ width: '100%' }}>
        <Typography.Title level={5} style={{ margin: 0 }}>
          {t('player.archive.title')}
        </Typography.Title>
        <label className="player-archive-field">
          <span>{t('player.archive.startLabel')}</span>
          <DatePicker
            showTime={{ format: 'HH:mm' }}
            format="YYYY-MM-DD HH:mm"
            style={{ width: '100%' }}
            disabled={!available}
            placeholder={t('player.archive.startPlaceholder')}
            value={startMs === null ? null : dayjs(startMs)}
            onChange={(value) => setStartMs(value ? value.toDate().getTime() : null)}
          />
        </label>
        <label className="player-archive-field">
          <span>{t('player.archive.durationLabel')}</span>
          <Select
            aria-label={t('player.archive.durationLabel')}
            style={{ width: '100%' }}
            disabled={!available}
            value={durationMinutes}
            options={durationOptions}
            onChange={(value) => setDurationMinutes(Number(value))}
          />
        </label>
        {!available && reasonKey && (
          <Typography.Text type="secondary">{t(reasonKey)}</Typography.Text>
        )}
        {available && validation && !validation.valid && validation.problem && (
          <Typography.Text type="danger">
            {t(`player.archive.validation.${validation.problem}`)}
          </Typography.Text>
        )}
        <Button
          type="primary"
          disabled={!playable}
          onClick={() => {
            if (startMs === null) return
            onPlay(new Date(startMs).toISOString(), durationMinutes, null)
          }}
        >
          {t('player.archive.play')}
        </Button>
      </Space>
    </section>
  )
}
