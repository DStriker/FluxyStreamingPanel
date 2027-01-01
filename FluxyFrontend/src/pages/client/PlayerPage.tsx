import PlayerScreen from '../../features/player/components/PlayerScreen'

/**
 * The client's online player page. The route is generated from the client navigation table
 * and guarded by the client area guard; the shared screen scopes subscription reads to the
 * caller's own `/client/subscriptions` rows.
 */
export default function PlayerPage(_props: { sectionKey: string }) {
  return <PlayerScreen role="Client" />
}
