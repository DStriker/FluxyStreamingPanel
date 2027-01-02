import { Button, Space, Tag, Typography } from 'antd'
import { DownloadOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { ClientSubscription } from '../types'
import { playlistDownloadAvailability, playlistDownloadTooltipKey } from '../playlistDownload'
import { hinted } from '../../../utils/hinted'

/** The client list row facts the read-only service strips need. */
type ClientServiceStripSubscription = Pick<
  ClientSubscription,
  | 'playlistId'
  | 'magMac'
  | 'enigma2Mac'
  | 'hasPlan'
  | 'supportsPlaylist'
  | 'supportsEnigma2'
  | 'supportsMag'
  | 'outputFormats'
>

/**
 * The subscription's present services as read-only strips: a tag and a value per service.
 *
 * Only a service the row actually carries is drawn. The playlist strip additionally carries the
 * compact «Скачать плейлист» button next to its id - a public read gated only by the row's
 * effective playlist capability (disabled with `noPlaylist`/`noCapability` otherwise). MAG and
 * Enigma2 stay read-only; there is no copy, add, remove, clear or regenerate control and no
 * "add a service" line - the client cabinet reads the row, it does not change it.
 */
export default function ClientServiceStrips({
  subscription,
  onDownload,
}: {
  subscription: ClientServiceStripSubscription
  /** Opens the shared PlaylistDownloadModal for this row; called only when download is allowed. */
  onDownload: () => void
}) {
  const { t } = useTranslation()

  if (
    subscription.playlistId === null &&
    subscription.magMac === null &&
    subscription.enigma2Mac === null
  ) {
    return null
  }

  const availability = playlistDownloadAvailability(subscription)
  const downloadLabel = t(playlistDownloadTooltipKey(availability))

  return (
    <Space direction="vertical" size={4} style={{ width: '100%' }}>
      {subscription.playlistId !== null && (
        <Space size={8} wrap>
          <Tag style={{ marginInlineEnd: 0 }}>{t('subscriptions.services.playlist')}</Tag>
          <Typography.Text code>{subscription.playlistId}</Typography.Text>
          {hinted(
            downloadLabel,
            <Button
              size="small"
              type="text"
              icon={<DownloadOutlined />}
              aria-label={downloadLabel}
              disabled={!availability.canDownload}
              onClick={() => {
                if (availability.canDownload) onDownload()
              }}
            />,
          )}
        </Space>
      )}
      {subscription.magMac !== null && (
        <Space size={8} wrap>
          <Tag style={{ marginInlineEnd: 0 }}>{t('subscriptions.services.mag')}</Tag>
          <Typography.Text code>{subscription.magMac}</Typography.Text>
        </Space>
      )}
      {subscription.enigma2Mac !== null && (
        <Space size={8} wrap>
          <Tag style={{ marginInlineEnd: 0 }}>{t('subscriptions.services.enigma2')}</Tag>
          <Typography.Text code>{subscription.enigma2Mac}</Typography.Text>
        </Space>
      )}
    </Space>
  )
}
