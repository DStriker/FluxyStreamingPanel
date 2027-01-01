import { describe, expect, it } from 'vitest'
import {
  makeResolvedStreamSnapshot,
  retainResolvedStream,
  selectResolvedStream,
  shouldSearchDeepLink,
} from '../../../src/features/player/streamSelection'
import type { PlayerApiVideoStream } from '../../../src/features/player/types'

const stream = (id: string): PlayerApiVideoStream => ({
  id,
  name: `Stream ${id}`,
  logo: null,
  epg_channel_id: null,
  category_id: 'cat',
  has_archive: false,
  archive_days: 0,
  created_at: '2026-12-30T12:00:00+00:00',
  stream_type: 'permanent',
  hls_capable: true,
})

const PLAYLIST = 'playlist-a'
const OTHER_PLAYLIST = 'playlist-b'

describe('stream selection snapshot across channel paging', () => {
  const playing = stream('11111111-1111-1111-1111-111111111111')
  const snapshot = makeResolvedStreamSnapshot(PLAYLIST, playing.id, playing)

  it('keeps the playing stream while the next channel page is pending or lacks it', () => {
    expect(snapshot).not.toBeNull()
    // Page changed: the new page has no data yet and the snapshot must still be selected.
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: null,
        snapshot,
        deepResult: null,
      }),
    ).toBe(playing)
    // Page arrived without the selected stream: the snapshot still keeps it playing.
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: stream('other'),
        snapshot,
        deepResult: null,
      }),
    ).toBe(playing)
    // A resolved snapshot disables the deep-link search, so paging cannot re-trigger it.
    expect(
      shouldSearchDeepLink({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        snapshot,
        foundInChannels: null,
      }),
    ).toBe(false)
  })

  it('prefers fresh current-page data and resolves an initial deep link through search', () => {
    const fresh = stream(playing.id)
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: fresh,
        snapshot,
        deepResult: null,
      }),
    ).toBe(fresh)
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: null,
        snapshot: null,
        deepResult: playing,
      }),
    ).toBe(playing)
    expect(
      shouldSearchDeepLink({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        snapshot: null,
        foundInChannels: null,
      }),
    ).toBe(true)
    expect(
      shouldSearchDeepLink({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        snapshot: null,
        foundInChannels: fresh,
      }),
    ).toBe(false)
  })

  it('discards snapshots for another playlist or stream and when content is disabled', () => {
    expect(retainResolvedStream(snapshot, OTHER_PLAYLIST, playing.id)).toBeNull()
    expect(retainResolvedStream(snapshot, PLAYLIST, 'other-stream')).toBeNull()
    expect(retainResolvedStream(snapshot, null, playing.id)).toBeNull()
    expect(retainResolvedStream(snapshot, PLAYLIST, playing.id)).toBe(snapshot)
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: OTHER_PLAYLIST,
        streamId: playing.id,
        foundInChannels: null,
        snapshot,
        deepResult: null,
      }),
    ).toBeNull()
    expect(
      selectResolvedStream({
        contentEnabled: false,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: playing,
        snapshot,
        deepResult: playing,
      }),
    ).toBeNull()
    expect(makeResolvedStreamSnapshot(PLAYLIST, 'other-stream', playing)).toBeNull()
  })

  it('does not switch to or search a lookup result that is not the selected stream', () => {
    expect(
      shouldSearchDeepLink({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        snapshot: null,
        foundInChannels: stream('different'),
      }),
    ).toBe(true)
    expect(
      selectResolvedStream({
        contentEnabled: true,
        playlistId: PLAYLIST,
        streamId: playing.id,
        foundInChannels: null,
        snapshot: null,
        deepResult: stream('different'),
      }),
    ).toBeNull()
  })
})
