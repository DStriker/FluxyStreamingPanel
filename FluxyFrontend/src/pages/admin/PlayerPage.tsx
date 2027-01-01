import PlayerScreen from '../../features/player/components/PlayerScreen'

/**
 * The administrator's online player page. The route is generated from the admin navigation
 * table and guarded by the admin area guard; the shared screen scopes subscription reads to
 * `/admin/subscriptions`.
 */
export default function PlayerPage(_props: { sectionKey: string }) {
  return <PlayerScreen role="Admin" />
}
