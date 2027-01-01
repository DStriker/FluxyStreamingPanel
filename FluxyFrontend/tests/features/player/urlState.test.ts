import { describe, expect, it } from 'vitest'
import {
  firstChannelSelection,
  firstPlaylistCapableSubscription,
  isUuid,
  needsPlayerUrlNormalization,
  parsePlayerUrlState,
  selectCategoryParams,
  selectStreamParams,
  streamSearchPageCount,
  switchSubscriptionParams,
  writePlayerUrlState,
} from '../../../src/features/player/urlState'
import type { PlayerApiVideoStream, PlayerSubscription } from '../../../src/features/player/types'

const SUB_A = '11111111-1111-1111-1111-111111111111'
const SUB_B = '22222222-2222-2222-2222-222222222222'
const CAT_A = '33333333-3333-3333-3333-333333333333'
const STREAM_A = '44444444-4444-4444-4444-444444444444'

const subscription = (id: string, playlistId: string | null): PlayerSubscription => ({
  id,
  playlistId,
  ownerName: 'owner',
  planName: 'plan',
  status: 'active',
})

const stream = (id: string, hls_capable: boolean): PlayerApiVideoStream => ({
  id,
  name: id,
  logo: null,
  epg_channel_id: null,
  category_id: CAT_A,
  has_archive: false,
  archive_days: 0,
  created_at: '2026-12-30T12:00:00+00:00',
  stream_type: 'permanent',
  hls_capable,
})

describe('player URL state', () => {
  it('parses only valid uuid values, treats category * as all and ignores playlistId', () => {
    expect(
      parsePlayerUrlState(
        new URLSearchParams(
          `subscriptionId=${SUB_A}&categoryId=${CAT_A}&streamId=${STREAM_A}&playlistId=evil`,
        ),
      ),
    ).toEqual({ subscriptionId: SUB_A, categoryId: CAT_A, streamId: STREAM_A })
    expect(
      parsePlayerUrlState(
        new URLSearchParams(`subscriptionId=not-a-uuid&categoryId=*&streamId=../../x`),
      ),
    ).toEqual({ subscriptionId: null, categoryId: null, streamId: null })
    expect(parsePlayerUrlState(new URLSearchParams('categoryId=*'))).toEqual({
      subscriptionId: null,
      categoryId: null,
      streamId: null,
    })
    expect(isUuid(SUB_A)).toBe(true)
    expect(isUuid('11111111-1111-1111-1111-11111111111z')).toBe(false)
    expect(isUuid(null)).toBe(false)
  })

  it('canonicalises accepted uppercase UUID parameters to lowercase everywhere', () => {
    const lowerSub = '11111111-1111-4111-8111-11111111111a'
    const lowerCat = '33333333-3333-4333-8333-33333333333b'
    const lowerStream = '44444444-4444-4444-8444-44444444444c'
    const upperSub = lowerSub.toUpperCase()
    const upperCat = lowerCat.toUpperCase()
    const upperStream = lowerStream.toUpperCase()
    const params = new URLSearchParams(
      `subscriptionId=${upperSub}&categoryId=${upperCat}&streamId=${upperStream}`,
    )

    expect(isUuid(upperSub)).toBe(true)
    expect(parsePlayerUrlState(params)).toEqual({
      subscriptionId: lowerSub,
      categoryId: lowerCat,
      streamId: lowerStream,
    })
    expect(needsPlayerUrlNormalization(params)).toBe(true)
    expect(writePlayerUrlState(params, parsePlayerUrlState(params)).toString()).toBe(
      `subscriptionId=${lowerSub}&categoryId=${lowerCat}&streamId=${lowerStream}`,
    )
    expect(parsePlayerUrlState(switchSubscriptionParams(params, upperSub))).toEqual({
      subscriptionId: lowerSub,
      categoryId: null,
      streamId: null,
    })
    expect(parsePlayerUrlState(selectCategoryParams(params, upperCat))).toEqual({
      subscriptionId: lowerSub,
      categoryId: lowerCat,
      streamId: null,
    })
    expect(parsePlayerUrlState(selectStreamParams(params, upperStream))).toEqual({
      subscriptionId: lowerSub,
      categoryId: lowerCat,
      streamId: lowerStream,
    })
  })

  it('normalizes invalid values and never writes a playlist id', () => {
    const params = new URLSearchParams(`subscriptionId=bad&streamId=${STREAM_A}&playlistId=evil`)
    expect(needsPlayerUrlNormalization(params)).toBe(true)
    const written = writePlayerUrlState(params, parsePlayerUrlState(params))
    expect(written.get('subscriptionId')).toBeNull()
    expect(written.get('streamId')).toBe(STREAM_A)
    expect(written.get('playlistId')).toBeNull()
    expect(needsPlayerUrlNormalization(written)).toBe(false)
    expect(needsPlayerUrlNormalization(new URLSearchParams(`categoryId=${CAT_A}`))).toBe(false)
    expect(needsPlayerUrlNormalization(new URLSearchParams('playlistId=evil'))).toBe(true)
    const next = writePlayerUrlState(written, {
      subscriptionId: SUB_A,
      categoryId: CAT_A,
      streamId: STREAM_A,
    })
    expect(parsePlayerUrlState(next)).toEqual({
      subscriptionId: SUB_A,
      categoryId: CAT_A,
      streamId: STREAM_A,
    })
    expect(next.get('playlistId')).toBeNull()
  })

  it('clears stream/category on subscription switch and stream on category change', () => {
    const params = new URLSearchParams(
      `subscriptionId=${SUB_A}&categoryId=${CAT_A}&streamId=${STREAM_A}`,
    )
    const switched = switchSubscriptionParams(params, SUB_B)
    expect(parsePlayerUrlState(switched)).toEqual({
      subscriptionId: SUB_B,
      categoryId: null,
      streamId: null,
    })
    const recategorized = selectCategoryParams(params, CAT_A)
    expect(parsePlayerUrlState(recategorized)).toEqual({
      subscriptionId: SUB_A,
      categoryId: CAT_A,
      streamId: null,
    })
    const cleared = selectCategoryParams(params, null)
    expect(parsePlayerUrlState(cleared)).toEqual({
      subscriptionId: SUB_A,
      categoryId: null,
      streamId: null,
    })
    const selected = selectStreamParams(recategorized, STREAM_A)
    expect(parsePlayerUrlState(selected)).toEqual({
      subscriptionId: SUB_A,
      categoryId: CAT_A,
      streamId: STREAM_A,
    })
    expect(selected.get('playlistId')).toBeNull()
  })

  it('auto-selects the first playlist-capable subscription and the first playable channel or first channel', () => {
    expect(firstPlaylistCapableSubscription([subscription(SUB_A, null), subscription(SUB_B, 'pl')])?.id).toBe(SUB_B)
    expect(firstPlaylistCapableSubscription([subscription(SUB_A, null)])).toBeNull()
    const unavailable = stream('u', false)
    const playable = stream('p', true)
    expect(firstChannelSelection([unavailable, playable])?.id).toBe('p')
    expect(firstChannelSelection([unavailable, stream('v', false)])?.id).toBe('u')
    expect(firstChannelSelection([])).toBeNull()
  })

  it('computes the deep-search page count from total and limit', () => {
    expect(streamSearchPageCount(0, 200)).toBe(0)
    expect(streamSearchPageCount(1, 200)).toBe(1)
    expect(streamSearchPageCount(200, 200)).toBe(1)
    expect(streamSearchPageCount(201, 200)).toBe(2)
    expect(streamSearchPageCount(Number.NaN, 200)).toBe(0)
    expect(streamSearchPageCount(10, 0)).toBe(0)
  })
})
