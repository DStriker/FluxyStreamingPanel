import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Alert, Button, Card, Space, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type { Role } from '../../../types'
import { messageForError } from '../../../utils/http'
import ChannelList from './ChannelList'
import ArchivePanel from './ArchivePanel'
import EpgPane from './EpgPane'
import SubscriptionPicker from './SubscriptionPicker'
import VideoStage from './VideoStage'
import {
  usePlayerBaseInfo,
  usePlayerEpg,
  usePlayerStreamSearch,
  usePlayerSubscriptionDetail,
  usePlayerSubscriptions,
  usePlayerVideoCategories,
  usePlayerVideoStreams,
} from '../hooks/queries'
import useNow from '../hooks/useNow'
import {
  PLAYER_PICKER_PAGE_SIZE,
  PLAYER_STREAM_PAGE_SIZE,
} from '../api'
import { archiveAvailability } from '../playability'
import {
  activeArchiveSelection,
  buildTimeshiftSegmentUrl,
  clampArchiveDuration,
  programmeWindowDuration,
  validateArchiveWindow,
} from '../archive'
import { currentProgramme } from '../epg'
import { isNeutralSubscriptionNotFoundError } from '../errors'
import { hasPlaylistId } from '../subscriptionPicker'
import {
  makeResolvedStreamSnapshot,
  retainResolvedStream,
  selectResolvedStream,
  shouldSearchDeepLink,
  type PlayerResolvedStreamSnapshot,
} from '../streamSelection'
import {
  firstChannelSelection,
  firstPlaylistCapableSubscription,
  needsPlayerUrlNormalization,
  parsePlayerUrlState,
  selectCategoryParams,
  selectStreamParams,
  switchSubscriptionParams,
  writePlayerUrlState,
} from '../urlState'
import type {
  PlayerApiProgramme,
  PlayerApiVideoStream,
  PlayerArchiveSelection,
  PlayerSubscription,
} from '../types'

interface PlayerScreenProps {
  role: Role
}

/**
 * The shared online player screen for all three role cabinets.
 *
 * Data comes only from the public Player API plus the role-scoped subscription picker
 * endpoints; playback lives in `VideoStage`, which imports hls.js dynamically inside its
 * effect. Nothing here reads a playlist id from the address: the playlist id always comes
 * from the role-resolved subscription row or detail.
 */
export default function PlayerScreen({ role }: PlayerScreenProps) {
  const { t, i18n } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()
  const parsed = parsePlayerUrlState(searchParams)
  const nowMs = useNow(30_000)
  const locale = i18n.resolvedLanguage ?? i18n.language ?? 'en'

  const [channelPage, setChannelPage] = useState(1)
  const [autoSelectStream, setAutoSelectStream] = useState(parsed.streamId === null)
  const [pickedSubscription, setPickedSubscription] = useState<PlayerSubscription | null>(null)
  const [resolvedStream, setResolvedStream] = useState<PlayerResolvedStreamSnapshot | null>(null)
  const [archiveSelection, setArchiveSelection] = useState<PlayerArchiveSelection | null>(null)
  const [archiveFormKey, setArchiveFormKey] = useState(0)
  const [retryNonce, setRetryNonce] = useState(0)
  const [hlsSupported, setHlsSupported] = useState<boolean | null>(null)
  const archiveNonceRef = useRef(0)
  const fallbackHandledRef = useRef<string | null>(null)
  const lastSubscriptionIdRef = useRef<string | null>(parsed.subscriptionId)
  const lastCategoryIdRef = useRef<string | null>(parsed.categoryId)

  const handleHlsSupportChange = useCallback((supported: boolean) => {
    setHlsSupported(supported)
  }, [])

  const pickerFirstQuery = usePlayerSubscriptions(role, {
    page: 1,
    pageSize: PLAYER_PICKER_PAGE_SIZE,
    search: '',
  })
  const detailQuery = usePlayerSubscriptionDetail(role, parsed.subscriptionId ?? undefined)

  const firstCapable = useMemo(
    () => firstPlaylistCapableSubscription(pickerFirstQuery.data?.items ?? []),
    [pickerFirstQuery.data],
  )
  const firstPageMatch = useMemo(() => {
    if (!parsed.subscriptionId) return null
    return (
      (pickerFirstQuery.data?.items ?? []).find((row) => row.id === parsed.subscriptionId) ?? null
    )
  }, [parsed.subscriptionId, pickerFirstQuery.data])
  const pickedMatch =
    pickedSubscription && pickedSubscription.id === parsed.subscriptionId
      ? pickedSubscription
      : null
  const detailSub = detailQuery.data ?? null
  const neutralDetailNotFound =
    parsed.subscriptionId !== null &&
    detailQuery.isError &&
    isNeutralSubscriptionNotFoundError(detailQuery.error)
  const subscriptionFallback =
    parsed.subscriptionId === null
      ? firstCapable
      : role !== 'Admin' && neutralDetailNotFound
        ? firstCapable
        : null
  const selectedSubscription =
    detailSub ?? pickedMatch ?? firstPageMatch ?? subscriptionFallback
  const subscriptionAligned =
    selectedSubscription !== null &&
    (parsed.subscriptionId === null || selectedSubscription.id === parsed.subscriptionId)
  const playlistId = subscriptionAligned ? selectedSubscription?.playlistId ?? null : null
  const noPlaylistSelection =
    subscriptionAligned && selectedSubscription !== null && !hasPlaylistId(selectedSubscription.playlistId)

  const baseInfoQuery = usePlayerBaseInfo(playlistId ?? undefined)
  const baseInfo = baseInfoQuery.data ?? null
  const baseStatus = baseInfo?.subscription.status ?? null
  const contentBlocked =
    baseStatus !== null && baseStatus !== 'active' && baseStatus !== 'trial'
  const contentEnabled = Boolean(playlistId && baseInfo && !contentBlocked)

  const categoriesQuery = usePlayerVideoCategories(playlistId ?? undefined, contentEnabled)
  const channelsQuery = usePlayerVideoStreams(
    playlistId ?? undefined,
    {
      categoryId: parsed.categoryId,
      page: channelPage,
      limit: PLAYER_STREAM_PAGE_SIZE,
    },
    contentEnabled,
  )
  const channels = channelsQuery.data?.items ?? []
  const foundInChannels = parsed.streamId
    ? channels.find((item) => item.id === parsed.streamId) ?? null
    : null
  const deepSearchEnabled = shouldSearchDeepLink({
    contentEnabled,
    playlistId,
    streamId: parsed.streamId,
    snapshot: resolvedStream,
    foundInChannels,
  })
  const deepSearchQuery = usePlayerStreamSearch(
    playlistId ?? undefined,
    parsed.streamId,
    deepSearchEnabled,
  )
  const deepResult =
    parsed.streamId && deepSearchQuery.data?.id === parsed.streamId
      ? deepSearchQuery.data
      : null
  const selectedStream = selectResolvedStream({
    contentEnabled,
    playlistId,
    streamId: parsed.streamId,
    foundInChannels,
    snapshot: resolvedStream,
    deepResult,
  })
  const selectedCandidate = foundInChannels ?? deepResult

  const searchingStream = deepSearchEnabled && deepSearchQuery.isPending
  const streamNotFound =
    deepSearchEnabled && deepSearchQuery.isSuccess && deepSearchQuery.data === null
  const streamLookupError = deepSearchEnabled && deepSearchQuery.isError

  const epgQuery = usePlayerEpg(
    playlistId ?? undefined,
    selectedStream?.id,
    contentEnabled && selectedStream !== null,
  )
  const programmes = useMemo(() => epgQuery.data ?? [], [epgQuery.data])
  const epgLoading = Boolean(selectedStream && epgQuery.isPending)
  const epgError = Boolean(selectedStream && epgQuery.isError)
  const current = useMemo(() => currentProgramme(programmes, nowMs), [programmes, nowMs])

  const subscriptionResolving =
    parsed.subscriptionId === null
      ? pickerFirstQuery.isPending
      : detailQuery.isPending && selectedSubscription === null
  const noSubscriptions =
    parsed.subscriptionId === null &&
    pickerFirstQuery.isSuccess &&
    firstCapable === null
  const stagePending =
    subscriptionResolving ||
    (selectedSubscription !== null && !subscriptionAligned) ||
    (playlistId !== null && baseInfoQuery.isPending) ||
    (contentEnabled && channelsQuery.isPending && selectedStream === null) ||
    searchingStream
  const noticeKey = contentBlocked
    ? null
    : noPlaylistSelection
      ? 'player.noPlaylist'
      : contentEnabled && parsed.streamId && streamNotFound
        ? 'player.errors.streamNotFound'
        : contentEnabled && parsed.streamId && streamLookupError
          ? 'player.errors.streamLookupFailed'
          : noSubscriptions
            ? 'player.noSubscriptions'
            : null

  const archiveInfo = selectedStream
    ? archiveAvailability(
        selectedStream,
        baseInfo?.subscription.allowed_output_formats ?? [],
        hlsSupported,
      )
    : { available: false, reasonKey: 'player.archive.noArchive' as const }
  const archivePanelAvailable = Boolean(selectedStream && !contentBlocked && archiveInfo.available)
  const archivePanelReasonKey = contentBlocked
    ? 'player.subscriptionUnavailable'
    : noPlaylistSelection
      ? 'player.noPlaylist'
      : !selectedStream
        ? 'player.archive.selectChannel'
        : archiveInfo.reasonKey
  const visibleArchiveSelection = activeArchiveSelection(
    archiveSelection,
    selectedStream?.id ?? null,
    contentBlocked,
  )

  const resetArchive = () => {
    setArchiveSelection(null)
    setArchiveFormKey((currentKey) => currentKey + 1)
  }

  // Normalise malformed address values, auto-select a role-scoped subscription when none is
  // valid, and fall back to the role's own first playlist-capable row when a reseller or
  // client deep-links a foreign/missing subscription. Admin detail refusals stay visible.
  useEffect(() => {
    if (needsPlayerUrlNormalization(searchParams)) {
      setSearchParams(writePlayerUrlState(searchParams, parsePlayerUrlState(searchParams)), {
        replace: true,
      })
      return
    }

    const currentUrl = parsePlayerUrlState(searchParams)

    if (!currentUrl.subscriptionId) {
      if (!pickerFirstQuery.isSuccess) return
      const first = firstPlaylistCapableSubscription(pickerFirstQuery.data?.items ?? [])
      if (first) {
        setSearchParams(
          writePlayerUrlState(searchParams, { ...currentUrl, subscriptionId: first.id }),
          { replace: true },
        )
      }
      return
    }

    if (
      neutralDetailNotFound &&
      role !== 'Admin' &&
      fallbackHandledRef.current !== currentUrl.subscriptionId
    ) {
      if (!pickerFirstQuery.isSuccess) return
      fallbackHandledRef.current = currentUrl.subscriptionId
      const first = firstPlaylistCapableSubscription(pickerFirstQuery.data?.items ?? [])

      if (first && first.id !== currentUrl.subscriptionId) {
        setPickedSubscription(first)
        setChannelPage(1)
        setAutoSelectStream(true)
        resetArchive()
        setSearchParams(switchSubscriptionParams(searchParams, first.id), { replace: true })
      } else if (!first) {
        setPickedSubscription(null)
        setSearchParams(
          writePlayerUrlState(searchParams, { ...currentUrl, subscriptionId: null }),
          { replace: true },
        )
      }
    }
  }, [
    searchParams,
    setSearchParams,
    pickerFirstQuery.isSuccess,
    pickerFirstQuery.data,
    neutralDetailNotFound,
    role,
  ])

  // Reset local paging/archive/auto-selection when the address's subscription or category
  // changes (including browser back/forward), without overriding a deep-linked stream.
  useEffect(() => {
    if (
      lastSubscriptionIdRef.current === parsed.subscriptionId &&
      lastCategoryIdRef.current === parsed.categoryId
    ) {
      return
    }

    lastSubscriptionIdRef.current = parsed.subscriptionId
    lastCategoryIdRef.current = parsed.categoryId
    setChannelPage(1)
    resetArchive()
    setAutoSelectStream(parsed.streamId === null)
  }, [parsed.subscriptionId, parsed.categoryId, parsed.streamId])

  // Retain a resolved stream snapshot only for its own playlist/stream identity; an explicit
  // subscription or stream change clears it, while channel paging keeps it.
  useEffect(() => {
    setResolvedStream((previous) =>
      previous && retainResolvedStream(previous, playlistId, parsed.streamId) ? previous : null,
    )
  }, [playlistId, parsed.streamId])

  // Resolve the current page row or deep-search result into that snapshot as soon as either
  // answers, without letting a pending next page replace a playing stream.
  useEffect(() => {
    if (!contentEnabled) return
    const next = makeResolvedStreamSnapshot(playlistId, parsed.streamId, selectedCandidate)
    if (!next) return

    setResolvedStream((previous) =>
      previous &&
      previous.playlistId === next.playlistId &&
      previous.streamId === next.streamId &&
      previous.stream === next.stream
        ? previous
        : next,
    )
  }, [contentEnabled, playlistId, parsed.streamId, selectedCandidate])

  // An archive selection belongs to one stream and is hidden/cleared when that stream is
  // gone or the subscription is blocked.
  useEffect(() => {
    if (!archiveSelection) return
    if (!visibleArchiveSelection) {
      setArchiveSelection(null)
      setArchiveFormKey((currentKey) => currentKey + 1)
    }
  }, [archiveSelection, visibleArchiveSelection])

  // After a subscription/category switch (or an initial open with no stream), select the
  // first playable channel on the loaded first page, or the first channel when none play.
  useEffect(() => {
    if (!autoSelectStream || !contentEnabled || !channelsQuery.isSuccess) return

    const pick = firstChannelSelection(channelsQuery.data?.items ?? [])
    setAutoSelectStream(false)

    if (pick && pick.id !== parsed.streamId) {
      setSearchParams(selectStreamParams(searchParams, pick.id), { replace: true })
    }
  }, [
    autoSelectStream,
    contentEnabled,
    channelsQuery.isSuccess,
    channelsQuery.data,
    parsed.streamId,
    searchParams,
    setSearchParams,
  ])

  const handleSelectSubscription = (subscription: PlayerSubscription) => {
    setPickedSubscription(subscription)
    setResolvedStream(null)
    setChannelPage(1)
    setAutoSelectStream(true)
    resetArchive()
    setSearchParams(switchSubscriptionParams(searchParams, subscription.id), { replace: true })
  }

  const handleSelectCategory = (categoryId: string | null) => {
    setResolvedStream(null)
    setChannelPage(1)
    setAutoSelectStream(true)
    resetArchive()
    setSearchParams(selectCategoryParams(searchParams, categoryId), { replace: true })
  }

  const handleSelectStream = (stream: PlayerApiVideoStream) => {
    if (stream.id === parsed.streamId) return
    setResolvedStream(makeResolvedStreamSnapshot(playlistId, stream.id, stream))
    setAutoSelectStream(false)
    resetArchive()
    setSearchParams(selectStreamParams(searchParams, stream.id), { replace: true })
  }

  const handlePageChange = (nextPage: number) => setChannelPage(nextPage)

  const startArchiveWindow = (
    startIso: string,
    durationMinutes: number,
    label: string | null,
  ) => {
    if (!playlistId || !selectedStream) return
    const duration = clampArchiveDuration(durationMinutes)
    const validation = validateArchiveWindow(startIso, duration, Date.now())

    if (!validation.valid) return

    const normalizedStart = new Date(Date.parse(startIso)).toISOString()
    const segmentUrl = buildTimeshiftSegmentUrl(
      playlistId,
      selectedStream.id,
      normalizedStart,
      duration,
      window.location.origin,
    )
    archiveNonceRef.current += 1
    setArchiveSelection({
      nonce: archiveNonceRef.current,
      streamId: selectedStream.id,
      startIso: normalizedStart,
      durationMinutes: duration,
      segmentUrl,
      label,
    })
  }

  const handlePlayProgramme = (programme: PlayerApiProgramme) => {
    if (!selectedStream || !archiveInfo.available) return
    startArchiveWindow(
      programme.start_date,
      programmeWindowDuration(programme, Date.now()),
      programme.title,
    )
  }

  const handleBackToLive = () => resetArchive()
  const handleRetry = () => setRetryNonce((nonce) => nonce + 1)
  const handleRetryEpg = () => void epgQuery.refetch()
  const handleRetryCategories = () => void categoriesQuery.refetch()
  const handleRetryStreams = () => void channelsQuery.refetch()
  const handleNoticeRetry = streamLookupError
    ? () => void deepSearchQuery.refetch()
    : null

  const displayStatus = baseStatus ?? selectedSubscription?.status ?? null
  const displayPlan = baseInfo?.subscription.tariff_plan ?? selectedSubscription?.planName ?? null
  const channelEmptyKey = noSubscriptions
    ? 'player.noSubscriptions'
    : noPlaylistSelection
      ? 'player.noPlaylist'
      : 'player.channelsEmpty'
  const epgEmptyKey = noSubscriptions
    ? 'player.noSubscriptions'
    : noPlaylistSelection
      ? 'player.noPlaylist'
      : 'player.selectChannelHint'
  const detailAlertError =
    parsed.subscriptionId !== null &&
    detailQuery.isError &&
    (role === 'Admin' || !neutralDetailNotFound)
  const pickerListError = pickerFirstQuery.isError && !selectedSubscription

  return (
    <Card
      className="page-card"
      title={t('player.title')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Space wrap size="small" align="center" className="player-context">
          <SubscriptionPicker
            role={role}
            selected={selectedSubscription}
            onSelect={handleSelectSubscription}
          />
          {displayStatus && (
            <Tag style={{ marginInlineEnd: 0 }}>{t(`player.statuses.${displayStatus}`)}</Tag>
          )}
          {displayPlan && (
            <Tag color="blue" style={{ marginInlineEnd: 0 }}>
              {displayPlan}
            </Tag>
          )}
          {selectedStream && <Typography.Text strong>{selectedStream.name}</Typography.Text>}
        </Space>

        {pickerListError && (
          <Alert
            type="error"
            showIcon
            title={messageForError(pickerFirstQuery.error, 'player.picker.loadFailed')}
            action={
              <Button size="small" onClick={() => void pickerFirstQuery.refetch()}>
                {t('actions.retry')}
              </Button>
            }
          />
        )}
        {detailAlertError && (
          <Alert
            type="error"
            showIcon
            title={messageForError(detailQuery.error, 'player.errors.subscriptionUnavailable')}
            action={
              <Button size="small" onClick={() => void detailQuery.refetch()}>
                {t('actions.retry')}
              </Button>
            }
          />
        )}
        {playlistId !== null && baseInfoQuery.isError && (
          <Alert
            type="error"
            showIcon
            title={t('player.errors.subscriptionUnavailable')}
            action={
              <Button size="small" onClick={() => void baseInfoQuery.refetch()}>
                {t('actions.retry')}
              </Button>
            }
          />
        )}

        <div className="player-grid">
          <div className="player-grid__channels">
            <ChannelList
              categories={categoriesQuery.data?.items ?? []}
              categoriesLoading={categoriesQuery.isPending && contentEnabled}
              categoriesError={categoriesQuery.isError && contentEnabled}
              onRetryCategories={handleRetryCategories}
              categoryId={parsed.categoryId}
              onCategoryChange={handleSelectCategory}
              streams={channels}
              streamsLoading={
                (contentEnabled && channelsQuery.isPending) || subscriptionResolving
              }
              streamsError={channelsQuery.isError && contentEnabled}
              onRetryStreams={handleRetryStreams}
              emptyKey={channelEmptyKey}
              page={channelPage}
              total={channelsQuery.data?.total ?? 0}
              pageSize={PLAYER_STREAM_PAGE_SIZE}
              onPageChange={handlePageChange}
              selectedStreamId={selectedStream?.id ?? null}
              onSelectStream={handleSelectStream}
              blocked={contentBlocked}
            />
          </div>
          <div className="player-grid__stage">
            <VideoStage
              playlistId={playlistId}
              stream={selectedStream}
              subscriptionStatus={baseStatus}
              archiveSelection={visibleArchiveSelection}
              onBackToLive={handleBackToLive}
              retryNonce={retryNonce}
              onRetry={handleRetry}
              onHlsSupportChange={handleHlsSupportChange}
              currentProgramme={current}
              currentProgrammeLoading={epgLoading || (stagePending && selectedStream === null)}
              currentProgrammeError={epgError}
              timeZone={baseInfo?.server.timezone ?? null}
              locale={locale}
              pending={stagePending}
              noticeKey={noticeKey}
              onNoticeRetry={handleNoticeRetry}
            />
          </div>
          <div className="player-grid__epg">
            <EpgPane
              programmes={programmes}
              loading={epgLoading}
              error={epgError}
              onRetry={handleRetryEpg}
              timeZone={baseInfo?.server.timezone ?? null}
              locale={locale}
              nowMs={nowMs}
              archiveAvailable={Boolean(selectedStream && archiveInfo.available)}
              currentProgrammeId={current?.id ?? null}
              hasStream={selectedStream !== null}
              blocked={contentBlocked}
              emptyKey={epgEmptyKey}
              onPlayProgramme={handlePlayProgramme}
            />
            <ArchivePanel
              key={`${playlistId ?? 'no-playlist'}-${selectedStream?.id ?? 'no-stream'}-${archiveFormKey}`}
              available={archivePanelAvailable}
              reasonKey={archivePanelReasonKey}
              nowMs={nowMs}
              onPlay={startArchiveWindow}
            />
          </div>
        </div>
      </Space>
    </Card>
  )
}
