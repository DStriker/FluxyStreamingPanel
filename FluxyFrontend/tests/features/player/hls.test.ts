import { describe, expect, it } from 'vitest'
import {
  buildLiveHlsEntryUrl,
  isSessionizedHlsUrl,
  normalizePlaylistBaseUrl,
  playbackErrorKey,
  resolveSessionizedSource,
} from '../../../src/features/player/hls'

describe('hls helper', () => {
  it('builds the encoded same-origin live HLS entry URL', () => {
    expect(buildLiveHlsEntryUrl('abc/def', 'stream id')).toBe(
      '/live/abc%2Fdef/stream%20id/hls',
    )
  })

  it('accepts only a same-origin sessionized final URL on the entry path', () => {
    const entry = '/live/playlist/stream/hls'
    const origin = 'https://panel.example'
    expect(
      isSessionizedHlsUrl(
        'https://panel.example/live/playlist/stream/hls?session=11111111-1111-1111-1111-111111111111',
        entry,
        origin,
      ),
    ).toBe(true)
    // Different origin, different path, missing session and the bare entry are all refused.
    expect(
      isSessionizedHlsUrl(
        'https://evil.example/live/playlist/stream/hls?session=abc',
        entry,
        origin,
      ),
    ).toBe(false)
    expect(
      isSessionizedHlsUrl(
        'https://panel.example/live/playlist/stream/other?session=abc',
        entry,
        origin,
      ),
    ).toBe(false)
    expect(
      isSessionizedHlsUrl('https://panel.example/live/playlist/stream/hls', entry, origin),
    ).toBe(false)
    expect(
      isSessionizedHlsUrl('https://panel.example/live/playlist/stream/hls?session=', entry, origin),
    ).toBe(false)
    expect(isSessionizedHlsUrl('not a url', entry, origin)).toBe(false)
  })

  it('resolves the preflight status and final URL into the source or a safe error', () => {
    const entry = '/live/p/s/hls'
    const origin = 'https://panel.example'
    expect(
      resolveSessionizedSource(
        entry,
        'https://panel.example/live/p/s/hls?session=abc',
        true,
        origin,
      ),
    ).toEqual({
      sourceUrl: 'https://panel.example/live/p/s/hls/?session=abc',
      errorKey: null,
    })
    expect(normalizePlaylistBaseUrl('https://panel.example/live/p/s/hls/?session=abc')).toBe(
      'https://panel.example/live/p/s/hls/?session=abc',
    )
    expect(normalizePlaylistBaseUrl('/live/p/s/hls?session=abc', origin)).toBe(
      'https://panel.example/live/p/s/hls/?session=abc',
    )
    expect(resolveSessionizedSource(entry, '', false, origin)).toEqual({
      sourceUrl: null,
      errorKey: 'player.errors.playbackUnavailable',
    })
    expect(
      resolveSessionizedSource(entry, 'https://panel.example/live/p/s/hls', true, origin),
    ).toEqual({ sourceUrl: null, errorKey: 'player.errors.playbackUnavailable' })
  })

  it('maps playback failures to safe localized keys for live and archive modes', () => {
    expect(playbackErrorKey('unsupported')).toBe('player.unsupported')
    expect(playbackErrorKey('unsupported', 'archive')).toBe('player.unsupported')
    expect(playbackErrorKey('preflight')).toBe('player.errors.playbackUnavailable')
    expect(playbackErrorKey('preflight', 'archive')).toBe('player.archive.unavailable')
    expect(playbackErrorKey('hlsNetwork')).toBe('player.errors.playbackFailed')
    expect(playbackErrorKey('hlsMedia')).toBe('player.errors.playbackFailed')
    expect(playbackErrorKey('hlsOther')).toBe('player.errors.playbackFailed')
    expect(playbackErrorKey('hlsNetwork', 'archive')).toBe('player.archive.unavailable')
    expect(playbackErrorKey('hlsMedia', 'archive')).toBe('player.errors.playbackFailed')
    expect(playbackErrorKey('hlsOther', 'archive')).toBe('player.errors.playbackFailed')
  })
})
