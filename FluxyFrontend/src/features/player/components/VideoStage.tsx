import { useEffect, useRef, useState } from 'react'
import { Alert, Button, Space, Spin, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type Hls from 'hls.js'
import type {
  PlayerApiProgramme,
  PlayerApiVideoStream,
  PlayerArchiveSelection,
  PlayerSubscriptionStatus,
} from '../types'
import {
  buildLiveHlsEntryUrl,
  playbackErrorKey,
  resolveSessionizedSource,
} from '../hls'
import {
  acquireArchiveBlob,
  buildArchiveManifest,
  type ArchiveBlobLease,
} from '../archive'
import { liveUnavailableReasonKey } from '../playability'
import { formatProgrammeRange, formatProgrammeTime } from '../epg'

interface VideoStageProps {
  playlistId: string | null
  stream: PlayerApiVideoStream | null
  subscriptionStatus: PlayerSubscriptionStatus | null
  archiveSelection: PlayerArchiveSelection | null
  onBackToLive: () => void
  retryNonce: number
  onRetry: () => void
  onHlsSupportChange: (supported: boolean) => void
  currentProgramme: PlayerApiProgramme | null
  currentProgrammeLoading: boolean
  currentProgrammeError: boolean
  timeZone: string | null
  locale: string
  pending: boolean
  noticeKey: string | null
  onNoticeRetry?: (() => void) | null
}

type StageState =
  | { kind: 'empty' }
  | { kind: 'loading' }
  | { kind: 'ready' }
  | { kind: 'blocked' }
  | { kind: 'unavailable'; reasonKey: string }
  | { kind: 'error'; errorKey: string; retryable: boolean }

/**
 * The player's centre pane: the HTML5 `<video>`, its loading/empty/unavailable/error states,
 * the live HLS playback effect and the archive Blob manifest playback effect.
 *
 * hls.js is dynamically imported only inside this playback effect, so it stays in the lazy
 * player chunk and never loads during Node `probe:render`. Cleanup aborts the preflight,
 * destroys the Hls instance, revokes the Blob URL and clears the video source.
 */
export default function VideoStage({
  playlistId,
  stream,
  subscriptionStatus,
  archiveSelection,
  onBackToLive,
  retryNonce,
  onRetry,
  onHlsSupportChange,
  currentProgramme,
  currentProgrammeLoading,
  currentProgrammeError,
  timeZone,
  locale,
  pending,
  noticeKey,
  onNoticeRetry,
}: VideoStageProps) {
  const { t } = useTranslation()
  const videoRef = useRef<HTMLVideoElement | null>(null)
  const [state, setState] = useState<StageState>({ kind: 'empty' })

  const streamId = stream?.id ?? null
  const streamHlsCapable = stream?.hls_capable === true
  const streamType = stream?.stream_type ?? null

  useEffect(() => {
    const video = videoRef.current

    if (!video) return

    const clearVideo = () => {
      try {
        video.pause()
      } catch {
        // A detached video element may refuse pause; clearing the source still matters.
      }
      video.removeAttribute('src')
      try {
        video.load()
      } catch {
        // The element is in an unimplemented media environment; no source remains anyway.
      }
    }

    clearVideo()

    let cancelled = false
    let failed = false
    let controller: AbortController | null = null
    let hlsInstance: Hls | null = null
    let lease: ArchiveBlobLease | null = null

    const stopHls = () => {
      if (hlsInstance) {
        hlsInstance.destroy()
        hlsInstance = null
      }
    }

    const cleanup = () => {
      cancelled = true
      controller?.abort()
      controller = null
      stopHls()
      if (lease) {
        lease.release()
        lease = null
      }
      clearVideo()
    }

    const blocked =
      subscriptionStatus !== null &&
      subscriptionStatus !== 'active' &&
      subscriptionStatus !== 'trial'

    if (!playlistId || !streamId) {
      setState(blocked ? { kind: 'blocked' } : { kind: 'empty' })
      return cleanup
    }

    if (blocked) {
      setState({ kind: 'blocked' })
      return cleanup
    }

    const fail = (errorKey: string, retryable = true) => {
      if (cancelled || failed) return
      failed = true
      stopHls()
      if (lease) {
        lease.release()
        lease = null
      }
      setState({ kind: 'error', errorKey, retryable })
    }

    const liveUnavailableReason = liveUnavailableReasonKey({
      stream_type: streamType ?? 'permanent',
      hls_capable: streamHlsCapable,
    })

    const archive =
      archiveSelection && archiveSelection.streamId === streamId ? archiveSelection : null

    if (!archive && !streamHlsCapable) {
      setState({
        kind: 'unavailable',
        reasonKey: liveUnavailableReason ?? 'player.unavailable.generic',
      })
      // The archive control still needs the browser-support fact even when live playback
      // is unavailable; importing hls.js here opens no session, instance or live request.
      void import('hls.js')
        .then((module) => {
          if (!cancelled) onHlsSupportChange(module.default.isSupported())
        })
        .catch(() => {
          if (!cancelled) onHlsSupportChange(false)
        })
      return cleanup
    }

    setState({ kind: 'loading' })

    void import('hls.js')
      .then(async (module) => {
        if (cancelled) return
        const HlsRuntime = module.default
        const supported = HlsRuntime.isSupported()
        onHlsSupportChange(supported)

        if (!supported) {
          fail('player.unsupported', false)
          return
        }

        const attachErrorHandler = (instance: Hls, mode: 'live' | 'archive') => {
          instance.on(HlsRuntime.Events.ERROR, (_event, data) => {
            if (cancelled || !data.fatal) return
            const kind =
              data.type === HlsRuntime.ErrorTypes.NETWORK_ERROR
                ? 'hlsNetwork'
                : data.type === HlsRuntime.ErrorTypes.MEDIA_ERROR
                  ? 'hlsMedia'
                  : 'hlsOther'
            fail(playbackErrorKey(kind, mode))
          })
          instance.on(HlsRuntime.Events.MANIFEST_PARSED, () => {
            if (cancelled) return
            setState({ kind: 'ready' })
            void video.play().catch(() => {})
          })
        }

        if (archive) {
          const manifest = buildArchiveManifest(
            archive.segmentUrl,
            archive.durationMinutes,
          )
          lease = acquireArchiveBlob(manifest)
          const instance = new HlsRuntime({ enableWorker: true })
          hlsInstance = instance
          attachErrorHandler(instance, 'archive')
          instance.attachMedia(video)
          instance.loadSource(lease.url)
          return
        }

        controller = new AbortController()
        const entryUrl = buildLiveHlsEntryUrl(playlistId, streamId)
        const origin = typeof window === 'undefined' ? '' : window.location.origin

        try {
          const response = await fetch(entryUrl, {
            method: 'GET',
            redirect: 'follow',
            cache: 'no-store',
            credentials: 'same-origin',
            signal: controller.signal,
          })
          const ok = response.ok
          const finalUrl = response.url
          try {
            await response.body?.cancel()
          } catch {
            // The body was already empty/consumed; the final URL is all that is kept.
          }
          if (cancelled) return

          const resolved = resolveSessionizedSource(entryUrl, finalUrl, ok, origin)

          if (!resolved.sourceUrl) {
            fail(resolved.errorKey ?? 'player.errors.playbackUnavailable')
            return
          }

          const instance = new HlsRuntime({ enableWorker: true })
          hlsInstance = instance
          attachErrorHandler(instance, 'live')
          instance.attachMedia(video)
          instance.loadSource(resolved.sourceUrl)
        } catch {
          if (cancelled || controller?.signal.aborted) return
          fail(playbackErrorKey('preflight', 'live'))
        }
      })
      .catch(() => {
        if (cancelled) return
        fail(playbackErrorKey('hlsOther', archive ? 'archive' : 'live'))
      })

    return cleanup
  }, [
    playlistId,
    streamId,
    streamHlsCapable,
    streamType,
    archiveSelection,
    subscriptionStatus,
    retryNonce,
    onHlsSupportChange,
  ])

  const viewState: StageState =
    pending && state.kind === 'empty' ? { kind: 'loading' } : state
  const stageBlocked =
    subscriptionStatus !== null &&
    subscriptionStatus !== 'active' &&
    subscriptionStatus !== 'trial'

  return (
    <section className="player-stage" aria-label={t('player.videoLabel')}>
      <div className="player-video-wrap">
        {/* Captions are not part of the Player API contract; the stream has no track metadata. */}
        {/* eslint-disable-next-line jsx-a11y/media-has-caption */}
        <video
          ref={videoRef}
          controls
          playsInline
          className="player-video"
          aria-label={t('player.videoLabel')}
        />
        {viewState.kind === 'loading' && (
          <div className="player-video-overlay" aria-live="polite">
            <Spin />
          </div>
        )}
      </div>
      {archiveSelection &&
        streamId !== null &&
        !stageBlocked &&
        archiveSelection.streamId === streamId && (
        <Alert
          className="player-archive-banner"
          type="info"
          showIcon
          title={
            archiveSelection.label
              ? t('player.archive.bannerWithProgramme', { programme: archiveSelection.label })
              : t('player.archive.bannerTitle')
          }
          description={t('player.archive.bannerDetail', {
            start: formatProgrammeTime(archiveSelection.startIso, timeZone, locale),
            minutes: archiveSelection.durationMinutes,
          })}
          action={
            <Button size="small" onClick={onBackToLive}>
              {t('player.archive.backToLive')}
            </Button>
          }
        />
      )}
      {viewState.kind === 'blocked' && (
        <Alert type="warning" showIcon title={t('player.subscriptionUnavailable')} />
      )}
      {viewState.kind === 'unavailable' && (
        <Alert type="warning" showIcon title={t(viewState.reasonKey)} />
      )}
      {viewState.kind === 'error' && (
        <Alert
          type="error"
          showIcon
          title={t(viewState.errorKey)}
          action={
            viewState.retryable ? (
              <Button size="small" onClick={onRetry}>
                {t('actions.retry')}
              </Button>
            ) : undefined
          }
        />
      )}
      {viewState.kind === 'empty' &&
        (noticeKey ? (
          <Alert
            type="warning"
            showIcon
            title={t(noticeKey)}
            action={
              onNoticeRetry ? (
                <Button size="small" onClick={onNoticeRetry}>
                  {t('actions.retry')}
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Typography.Text type="secondary">{t('player.selectChannel')}</Typography.Text>
        ))}
      <div className="player-current-programme">
        <div className="player-current-programme__head">
          <Typography.Title level={5} style={{ margin: 0 }}>
            {t('player.currentProgramme')}
          </Typography.Title>
          {currentProgramme && (
            <Tag color="processing" style={{ marginInlineEnd: 0 }}>
              {t('player.epgNow')}
            </Tag>
          )}
        </div>
        {currentProgrammeLoading ? (
          <Spin size="small" />
        ) : currentProgrammeError ? (
          <Typography.Text type="secondary">{t('player.errors.epgLoadFailed')}</Typography.Text>
        ) : currentProgramme ? (
          <>
            <Space wrap size={8}>
              <Typography.Text strong>{currentProgramme.title}</Typography.Text>
              <Typography.Text type="secondary">
                {formatProgrammeRange(
                  currentProgramme.start_date,
                  currentProgramme.end_date,
                  timeZone,
                  locale,
                )}
              </Typography.Text>
            </Space>
            {currentProgramme.description && (
              <Typography.Paragraph style={{ margin: 0 }}>
                {currentProgramme.description}
              </Typography.Paragraph>
            )}
          </>
        ) : (
          <Typography.Text type="secondary">{t('player.noCurrentProgramme')}</Typography.Text>
        )}
      </div>
    </section>
  )
}
