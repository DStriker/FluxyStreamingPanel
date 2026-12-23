import { Space, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type { ClientSubscription } from '../types'

/**
 * The subscription's present services as read-only blocks: one tag and one value per service.
 *
 * Only a service the row actually carries is drawn. There is no copy, add, remove, clear or
 * regenerate control and no "add a service" line in Increment 1 - the client cabinet reads the
 * row, it does not change it.
 */
export default function ClientServiceStrips({
  subscription,
}: {
  subscription: Pick<ClientSubscription, 'playlistId' | 'magMac' | 'enigma2Mac'>
}) {
  const { t } = useTranslation()

  const strips = [
    subscription.playlistId !== null
      ? {
          key: 'playlist',
          label: t('subscriptions.services.playlist'),
          value: subscription.playlistId,
        }
      : null,
    subscription.magMac !== null
      ? { key: 'mag', label: t('subscriptions.services.mag'), value: subscription.magMac }
      : null,
    subscription.enigma2Mac !== null
      ? {
          key: 'enigma2',
          label: t('subscriptions.services.enigma2'),
          value: subscription.enigma2Mac,
        }
      : null,
  ].filter((strip): strip is { key: string; label: string; value: string } => strip !== null)

  if (strips.length === 0) return null

  return (
    <Space direction="vertical" size={4} style={{ width: '100%' }}>
      {strips.map((strip) => (
        <Space key={strip.key} size={8} wrap>
          <Tag style={{ marginInlineEnd: 0 }}>{strip.label}</Tag>
          <Typography.Text code>{strip.value}</Typography.Text>
        </Space>
      ))}
    </Space>
  )
}
