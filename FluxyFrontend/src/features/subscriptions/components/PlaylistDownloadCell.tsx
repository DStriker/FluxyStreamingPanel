import { Button, Space, Typography } from 'antd'
import { DownloadOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { playlistDownloadAvailability } from '../playlistDownload'
import type { PlaylistDownloadTarget } from '../playlistDownload'
import { hinted } from '../../../utils/hinted'

/**
 * One subscription list row's «Плейлист» cell: the playlist id in monospace (ellipsis with the
 * full value on hover) and the compact «Скачать плейлист» icon button beside it.
 *
 * The button is the row's only download affordance: it is not part of the row actions menu and
 * never appears on the edit form/details. Its availability comes from
 * `playlistDownloadAvailability(target)` over the row's effective capability fields; when the
 * subscription has no playlist id, or has no allowed family/stream format, the button is disabled
 * with the matching localized hint as its tooltip and accessible name. A null playlist id draws
 * a quiet dash beside the still-disabled button so the reason remains reachable.
 */
export default function PlaylistDownloadCell({
  target,
  onDownload,
}: {
  /** The row's effective playlist download target. */
  target: PlaylistDownloadTarget
  /** Opens the shared PlaylistDownloadModal for this row; called only when download is allowed. */
  onDownload: () => void
}) {
  const { t } = useTranslation()
  const availability = playlistDownloadAvailability(target)
  const playlistId = target.playlistId
  const hasPlaylist = availability.hasPlaylist

  const label = availability.canDownload
    ? t('subscriptions.playlistDownload.action')
    : availability.disabledHintKey === 'noPlaylist'
      ? t('subscriptions.playlistDownload.noPlaylist')
      : t('subscriptions.playlistDownload.noCapability')

  const downloadButton = (
    <Button
      type="text"
      size="small"
      icon={<DownloadOutlined />}
      aria-label={label}
      disabled={!availability.canDownload}
      onClick={() => {
        if (availability.canDownload) onDownload()
      }}
    />
  )

  return (
    <Space size={6} style={{ width: '100%', minWidth: 0 }} align="center">
      {hasPlaylist ? (
        <Typography.Text
          code
          style={{ flex: 1, minWidth: 0 }}
          ellipsis={{ tooltip: playlistId ?? undefined }}
        >
          {playlistId}
        </Typography.Text>
      ) : (
        <Typography.Text type="secondary" style={{ flex: 1, minWidth: 0 }}>
          —
        </Typography.Text>
      )}
      {hinted(label, downloadButton)}
    </Space>
  )
}
