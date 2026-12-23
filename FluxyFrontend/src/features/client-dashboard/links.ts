/**
 * Deep links inside the client area, built from `areaForRole("Client")` rather than from
 * hardcoded route strings. Pure functions so the unit tests can pin the query-string shape.
 */
const baseOf = (area: string): string => area.replace(/\/+$/, '')

export const clientSubscriptionsPath = (area: string): string =>
  `${baseOf(area)}/subscriptions`

export const clientSubscriptionPath = (area: string, id: string): string =>
  `${baseOf(area)}/subscriptions/${encodeURIComponent(id)}`

export const clientTariffPlansPath = (area: string): string => `${baseOf(area)}/tariff-plans`

export const clientLiveConnectionsPath = (area: string, subscriptionId?: string): string =>
  withSubscription(`${baseOf(area)}/live-connections`, subscriptionId)

export const clientConnectionLogsPath = (area: string, subscriptionId?: string): string =>
  withSubscription(`${baseOf(area)}/connection-logs`, subscriptionId)

export const clientSupportPath = (area: string): string => `${baseOf(area)}/tickets`

export const clientSeriesPath = (area: string): string => `${baseOf(area)}/series`

export const clientSeriesEpisodesPath = (area: string, seriesId: string): string =>
  `${baseOf(area)}/series/${encodeURIComponent(seriesId)}/episodes`

const withSubscription = (path: string, subscriptionId?: string): string =>
  subscriptionId
    ? `${path}?${new URLSearchParams({ subscriptionId }).toString()}`
    : path
