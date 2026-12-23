import { describe, expect, it } from 'vitest'
import { groupKeyForPath, menuItemPath, menuPath } from '../../src/utils/navigation'

/**
 * The rail's address rules, asserted as functions rather than through a render.
 *
 * `AccountSidebar` uses both of these on every page: `menuPath` builds the key antd
 * selects and `groupKeyForPath` decides which category is open. A render cannot reach the
 * second half meaningfully - every probe lands before the first effect - so the path rules
 * themselves are checked here, the way the other navigation-adjacent mirrors are.
 */

describe('menuPath', () => {
  it('builds a section address under the role area', () => {
    expect(menuPath('Admin', 'users')).toBe('/admin/users')
    expect(menuPath('Client', 'subscriptions')).toBe('/client/subscriptions')
    expect(menuPath('Reseller', 'sessions/active')).toBe('/reseller/sessions/active')
  })

  it('takes the landing page for the item with no path of its own', () => {
    expect(menuPath('Admin', '')).toBe('/admin/dashboard')
    expect(menuPath('Client', '')).toBe('/client/index')
  })
})

describe('menuItemPath', () => {
  it('opens the section an item key names, without repeating its segment', () => {
    expect(menuItemPath('Admin', 'videoStreamsManage')).toBe('/admin/video-streams')
    expect(menuItemPath('Admin', 'streamProblems')).toBe('/admin/stream-problems')
  })

  it('opens each of the five reseller content pages at its own address', () => {
    expect(menuItemPath('Reseller', 'contentVideoStreams')).toBe('/reseller/video-streams')
    expect(menuItemPath('Reseller', 'contentAudioStreams')).toBe('/reseller/audio-streams')
    expect(menuItemPath('Reseller', 'contentVideoOnDemand')).toBe('/reseller/video-on-demand')
    expect(menuItemPath('Reseller', 'contentSeries')).toBe('/reseller/series')
    expect(menuItemPath('Reseller', 'contentBouquets')).toBe('/reseller/bouquets')
  })

  it('opens each of the client pages at its own address', () => {
    expect(menuItemPath('Client', 'clientSubscriptions')).toBe('/client/subscriptions')
    expect(menuItemPath('Client', 'clientTariffPlans')).toBe('/client/tariff-plans')
    expect(menuItemPath('Client', 'clientLiveConnections')).toBe('/client/live-connections')
    expect(menuItemPath('Client', 'clientConnectionLogs')).toBe('/client/connection-logs')
    expect(menuItemPath('Client', 'clientContentVideoStreams')).toBe('/client/video-streams')
    expect(menuItemPath('Client', 'clientContentAudioStreams')).toBe('/client/audio-streams')
    expect(menuItemPath('Client', 'clientContentVideoOnDemand')).toBe('/client/video-on-demand')
    expect(menuItemPath('Client', 'clientContentSeries')).toBe('/client/series')
    expect(menuItemPath('Client', 'clientContentBouquets')).toBe('/client/bouquets')
    expect(menuItemPath('Client', 'orders')).toBeNull()
  })

  it('answers null when the role has no such item', () => {
    expect(menuItemPath('Client', 'videoStreamsManage')).toBeNull()
    expect(menuItemPath('Reseller', 'content')).toBeNull()
  })
})

describe('groupKeyForPath', () => {
  it('names the category of each menu page', () => {
    expect(groupKeyForPath('Admin', '/admin/dashboard')).toBe('overview')
    expect(groupKeyForPath('Admin', '/admin/backups')).toBe('overview')
    expect(groupKeyForPath('Admin', '/admin/users')).toBe('users')
    expect(groupKeyForPath('Admin', '/admin/subscriptions')).toBe('subscriptions')
    // The MAG event log is a menu item of the subscriptions group, so the group stays open on
    // its own address even though the address mirrors the backend's route rather than nesting
    // under the group's prefix.
    expect(groupKeyForPath('Admin', '/admin/mag-events')).toBe('subscriptions')
    expect(groupKeyForPath('Admin', '/admin/video-streams/categories')).toBe('videoStreams')
    expect(groupKeyForPath('Client', '/client/sessions/active')).toBe('account')
  })

  it('owns addresses that have no menu item of their own', () => {
    // The edit forms are `extra` routes: the table's row action opens them, and a reload
    // there must still leave the category that contains their list expanded.
    expect(groupKeyForPath('Admin', '/admin/users/8f3c1e2a')).toBe('users')
    // The subscription edit form is the same shape, and the subscriptions table owns it.
    expect(groupKeyForPath('Admin', '/admin/subscriptions/8f3c1e2a')).toBe('subscriptions')
    expect(groupKeyForPath('Admin', '/admin/user-groups/add')).toBe('users')
    expect(groupKeyForPath('Admin', '/admin/video-streams/8f3c1e2a')).toBe('videoStreams')
    // The refused-request log mirrors the backend's own address (`admin/api-request-failures`)
    // instead of nesting under the group's prefix - the credit-logs treatment - so the
    // three-list group stays open on it, and the old nested address no longer owns anything.
    expect(groupKeyForPath('Admin', '/admin/api-request-failures')).toBe('blacklists')
    expect(groupKeyForPath('Admin', '/admin/blacklists/api-request-failures')).toBeNull()
  })

  it('ignores a trailing slash, as the sidebar does before matching', () => {
    expect(groupKeyForPath('Admin', '/admin/users/')).toBe('users')
  })

  it('requires a whole path segment rather than a string prefix', () => {
    // `/admin/users` must not claim a sibling whose name merely starts with it - the
    // boundary slash is the difference between ownership and a substring.
    expect(groupKeyForPath('Admin', '/admin/usersomething')).toBeNull()
  })

  it('answers null for a path no category covers', () => {
    expect(groupKeyForPath('Admin', '/admin/unknown')).toBeNull()
  })

  it('files the client subscriptions, content and child routes under their groups', () => {
    expect(groupKeyForPath('Client', '/client/index')).toBe('overview')
    expect(groupKeyForPath('Client', '/client/subscriptions')).toBe('subscriptions')
    expect(groupKeyForPath('Client', '/client/subscriptions/8f3c1e2a')).toBe('subscriptions')
    expect(groupKeyForPath('Client', '/client/tariff-plans')).toBe('subscriptions')
    expect(groupKeyForPath('Client', '/client/live-connections')).toBe('subscriptions')
    expect(groupKeyForPath('Client', '/client/connection-logs')).toBe('subscriptions')
    expect(groupKeyForPath('Client', '/client/video-streams')).toBe('content')
    expect(groupKeyForPath('Client', '/client/audio-streams')).toBe('content')
    expect(groupKeyForPath('Client', '/client/video-on-demand')).toBe('content')
    expect(groupKeyForPath('Client', '/client/series')).toBe('content')
    expect(groupKeyForPath('Client', '/client/series/8f3c1e2a/episodes')).toBe('content')
    expect(groupKeyForPath('Client', '/client/bouquets')).toBe('content')
    expect(groupKeyForPath('Client', '/client/content')).toBeNull()
    expect(groupKeyForPath('Client', '/client/orders')).toBeNull()
  })

  it('files the five reseller content pages and their child routes under content', () => {
    expect(groupKeyForPath('Reseller', '/reseller/video-streams')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/audio-streams')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/video-on-demand')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/series')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/bouquets')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/series/8f3c1e2a/episodes')).toBe('content')
    expect(groupKeyForPath('Reseller', '/reseller/bouquets/8f3c1e2a/content')).toBe('content')
    // The old `/reseller/content` and `/reseller/content/...` addresses are only redirects,
    // not menu pages.
    expect(groupKeyForPath('Reseller', '/reseller/content')).toBeNull()
    expect(groupKeyForPath('Reseller', '/reseller/content/video-streams')).toBeNull()
    expect(groupKeyForPath('Reseller', '/reseller/content/series')).toBeNull()
  })

  it('files the ticket queues under their own groups, and owns the detail addresses', () => {
    // The admin queue is a users-group entry; the two account-area queues have a support
    // group of their own, placed before `account` on the owner's requirement.
    expect(groupKeyForPath('Admin', '/admin/tickets')).toBe('users')
    expect(groupKeyForPath('Client', '/client/tickets')).toBe('support')
    expect(groupKeyForPath('Reseller', '/reseller/tickets')).toBe('support')

    // The details are `extra` routes with no menu item, so the group that contains their list
    // has to keep owning them - the same rule the users edit form follows.
    expect(groupKeyForPath('Admin', '/admin/tickets/8f3c1e2a')).toBe('users')
    expect(groupKeyForPath('Client', '/client/tickets/8f3c1e2a')).toBe('support')
    expect(groupKeyForPath('Reseller', '/reseller/tickets/8f3c1e2a')).toBe('support')

    // And the detail address is not a second way to reach a different group's list.
    expect(groupKeyForPath('Admin', '/admin/ticketsomething')).toBeNull()
  })
})
