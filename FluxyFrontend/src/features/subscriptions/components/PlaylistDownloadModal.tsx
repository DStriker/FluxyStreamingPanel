import { useEffect } from 'react'
import { Form, Modal, Select } from 'antd'
import { useTranslation } from 'react-i18next'
import { playlistDownloadAvailability, playlistDownloadUrl } from '../playlistDownload'
import type { PlaylistDownloadTarget, PlaylistStreamType } from '../playlistDownload'
import type { PlaylistTypeSlug } from '../playlistTypes'

/**
 * The shared «Скачать плейлист» dialog: pick an available playlist type and an available
 * stream type, then open the public `/playlist/{id}/{type}/{stream}` URL in a new tab.
 *
 * Options come only from `playlistDownloadAvailability`, so the picker offers exactly the
 * families and stream types the subscription's effective capability allows. The dialog defaults
 * to `m3u` and `ts` when those are available, otherwise to the first available entry, and resets
 * to those defaults every time it opens for a subscription.
 *
 * Opening the URL is a plain `window.open(..., '_blank', 'noopener,noreferrer')`: the backend
 * answers with an attachment (`Content-Disposition`), the browser handles the download, and
 * the playlist body never enters React state. There is no network call here and no extra
 * dependency.
 */

/** The form values: optional until the reset effect seeds the availability defaults. */
interface PlaylistDownloadFormValues {
  playlistType?: PlaylistTypeSlug
  streamType?: PlaylistStreamType
}

export default function PlaylistDownloadModal({
  open,
  target,
  onClose,
}: {
  /** Whether the dialog is open; the page owns this state. */
  open: boolean
  /** The subscription the dialog is about, or null while closed. */
  target: PlaylistDownloadTarget | null
  /** Closes the dialog; the page owns the state behind `open`. */
  onClose: () => void
}) {
  const { t } = useTranslation()
  const [form] = Form.useForm<PlaylistDownloadFormValues>()

  const availability = target ? playlistDownloadAvailability(target) : null

  /**
   * The fourteen playlist-type labels, written as literal translation calls so the i18n audit
   * can see every slug's key. Keyed by the union, so a missing slug is a compile error.
   */
  const typeLabels: Record<PlaylistTypeSlug, string> = {
    m3u: t('subscriptions.playlistDownload.types.m3u'),
    m3u_short: t('subscriptions.playlistDownload.types.m3u_short'),
    enigma2_oe16: t('subscriptions.playlistDownload.types.enigma2_oe16'),
    dreambox_oe20: t('subscriptions.playlistDownload.types.dreambox_oe20'),
    gigablue: t('subscriptions.playlistDownload.types.gigablue'),
    octagon: t('subscriptions.playlistDownload.types.octagon'),
    starlive_v3: t('subscriptions.playlistDownload.types.starlive_v3'),
    starlive_v4: t('subscriptions.playlistDownload.types.starlive_v4'),
    starlive_v5: t('subscriptions.playlistDownload.types.starlive_v5'),
    webtv_list: t('subscriptions.playlistDownload.types.webtv_list'),
    spark: t('subscriptions.playlistDownload.types.spark'),
    gst: t('subscriptions.playlistDownload.types.gst'),
    ipset_cfg: t('subscriptions.playlistDownload.types.ipset_cfg'),
    zorro: t('subscriptions.playlistDownload.types.zorro'),
  }

  const streamTypeLabels: Record<PlaylistStreamType, string> = {
    ts: t('subscriptions.playlistDownload.streamTypes.ts'),
    hls: t('subscriptions.playlistDownload.streamTypes.hls'),
  }

  /** Resets the two selects to the target's availability defaults whenever the dialog opens. */
  useEffect(() => {
    if (!open || !target) return

    const next = playlistDownloadAvailability(target)

    form.setFieldsValue({
      playlistType: next.defaultType ?? undefined,
      streamType: next.defaultStreamType ?? undefined,
    })
  }, [open, target, form])

  const typeOptions = (availability?.types ?? []).map((type) => ({
    value: type.slug,
    label: typeLabels[type.slug],
  }))

  const streamOptions = (availability?.streamTypes ?? []).map((streamType) => ({
    value: streamType,
    label: streamTypeLabels[streamType],
  }))

  const submit = ({ playlistType, streamType }: PlaylistDownloadFormValues) => {
    const playlistId = target?.playlistId

    if (!availability?.canDownload || !playlistId || !playlistType || !streamType) return

    window.open(playlistDownloadUrl(playlistId, playlistType, streamType), '_blank', 'noopener,noreferrer')
    onClose()
  }

  const confirmDisabled =
    !availability?.canDownload ||
    availability.defaultType === null ||
    availability.defaultStreamType === null

  return (
    <Modal
      title={t('subscriptions.playlistDownload.title')}
      open={open}
      okText={t('subscriptions.playlistDownload.download')}
      okButtonProps={{ disabled: confirmDisabled }}
      cancelText={t('actions.cancel')}
      onOk={() => form.submit()}
      onCancel={onClose}
    >
      <Form form={form} layout="vertical" onFinish={submit}>
        <Form.Item
          name="playlistType"
          label={t('subscriptions.playlistDownload.playlistType')}
        >
          <Select
            showSearch
            optionFilterProp="label"
            aria-label={t('subscriptions.playlistDownload.playlistType')}
            options={typeOptions}
          />
        </Form.Item>
        <Form.Item name="streamType" label={t('subscriptions.playlistDownload.streamType')}>
          <Select
            aria-label={t('subscriptions.playlistDownload.streamType')}
            options={streamOptions}
          />
        </Form.Item>
      </Form>
    </Modal>
  )
}
