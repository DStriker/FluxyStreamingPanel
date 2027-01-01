import { describe, expect, it } from 'vitest'
import {
  hasPlaylistId,
  mapSubscriptionPage,
  subscriptionLabel,
  toPlayerSubscription,
} from '../../../src/features/player/subscriptionPicker'
import { rolePlayerPath, roleSubscriptionBasePath } from '../../../src/features/player/roleScope'

describe('role scoping', () => {
  it('maps each role to its own subscriptions endpoints and player route', () => {
    expect(roleSubscriptionBasePath('Admin')).toBe('/admin/subscriptions')
    expect(roleSubscriptionBasePath('Reseller')).toBe('/reseller/subscriptions')
    expect(roleSubscriptionBasePath('Client')).toBe('/client/subscriptions')
    expect(rolePlayerPath('Admin')).toBe('/admin/player')
    expect(rolePlayerPath('Reseller')).toBe('/reseller/player')
    expect(rolePlayerPath('Client')).toBe('/client/player')
  })
})

describe('subscription picker mapping', () => {
  it('maps an admin or reseller row with owner, plan and playlist id', () => {
    expect(
      toPlayerSubscription({
        id: 's1',
        playlistId: ' 0123456789abcdef0123456789abcdef ',
        status: 'active',
        tariffPlanName: ' Standard ',
        username: ' alice ',
      }),
    ).toEqual({
      id: 's1',
      playlistId: '0123456789abcdef0123456789abcdef',
      ownerName: 'alice',
      planName: 'Standard',
      status: 'active',
    })
  })

  it('maps a client row without owner and treats an absent playlist id as null', () => {
    expect(
      toPlayerSubscription({
        id: 's2',
        playlistId: null,
        status: 'expired',
        tariffPlanName: null,
      }),
    ).toEqual({
      id: 's2',
      playlistId: null,
      ownerName: null,
      planName: null,
      status: 'expired',
    })
    expect(hasPlaylistId('')).toBe(false)
    expect(hasPlaylistId('   ')).toBe(false)
    expect(hasPlaylistId(null)).toBe(false)
    expect(hasPlaylistId('abc')).toBe(true)
  })

  it('maps a page and formats a label without inventing missing fields', () => {
    const page = mapSubscriptionPage({
      items: [
        { id: 's1', playlistId: 'p1', status: 'active', tariffPlanName: 'Plan', username: 'bob' },
        { id: 's2', playlistId: null, status: 'blocked', tariffPlanName: null },
      ],
      total: 2,
      page: 1,
      pageSize: 20,
    })
    expect(page.total).toBe(2)
    expect(page.items.map((row) => row.id)).toEqual(['s1', 's2'])
    expect(subscriptionLabel(page.items[0]!)).toBe('bob — Plan')
    expect(subscriptionLabel(page.items[1]!)).toBe('s2')
    expect(
      subscriptionLabel({
        id: 's3',
        playlistId: 'p3',
        ownerName: null,
        planName: 'Only plan',
        status: 'trial',
      }),
    ).toBe('Only plan')
  })
})
