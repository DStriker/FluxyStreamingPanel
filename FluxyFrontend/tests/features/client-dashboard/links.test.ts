import { describe, expect, it } from 'vitest'
import {
  clientConnectionLogsPath,
  clientLiveConnectionsPath,
  clientSeriesEpisodesPath,
  clientSubscriptionPath,
  clientSubscriptionsPath,
  clientSupportPath,
  clientTariffPlansPath,
} from '../../../src/features/client-dashboard/links'

/**
 * The client deep links stay under the caller's area and carry the drill-down query where the
 * screen reads it.
 */
describe('client links', () => {
  it('builds subscription and tariff paths under the given area', () => {
    expect(clientSubscriptionsPath('/client')).toBe('/client/subscriptions')
    expect(clientSubscriptionPath('/client', 'abc')).toBe('/client/subscriptions/abc')
    expect(clientTariffPlansPath('/client')).toBe('/client/tariff-plans')
    expect(clientSupportPath('/client')).toBe('/client/tickets')
    expect(clientSubscriptionsPath('/client/')).toBe('/client/subscriptions')
  })

  it('adds the subscription drill-down only when one is named', () => {
    expect(clientLiveConnectionsPath('/client')).toBe('/client/live-connections')
    expect(clientLiveConnectionsPath('/client', 'sub-1')).toBe(
      '/client/live-connections?subscriptionId=sub-1',
    )
    expect(clientConnectionLogsPath('/client', 'sub-1')).toBe(
      '/client/connection-logs?subscriptionId=sub-1',
    )
  })

  it('encodes identifiers and builds the series child address', () => {
    expect(clientSubscriptionPath('/client', 'a/b')).toBe('/client/subscriptions/a%2Fb')
    expect(clientSeriesEpisodesPath('/client', 'series-1')).toBe(
      '/client/series/series-1/episodes',
    )
  })
})
