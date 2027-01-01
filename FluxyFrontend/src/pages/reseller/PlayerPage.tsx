import PlayerScreen from '../../features/player/components/PlayerScreen'

/**
 * The reseller's online player page. The route is generated from the reseller navigation
 * table and guarded by the reseller area guard; the shared screen scopes subscription reads
 * to the reseller's own `/reseller/subscriptions` rows.
 */
export default function PlayerPage(_props: { sectionKey: string }) {
  return <PlayerScreen role="Reseller" />
}
