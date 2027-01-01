import { useState } from 'react'
import {
  Alert,
  Button,
  Input,
  Modal,
  Space,
  Spin,
  Tag,
  Typography,
} from 'antd'
import { SwapOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { Role } from '../../../types'
import { messageForError } from '../../../utils/http'
import { hinted } from '../../../utils/hinted'
import { PLAYER_PICKER_PAGE_SIZE } from '../api'
import { usePlayerSubscriptions } from '../hooks/queries'
import {
  hasPlaylistId,
  subscriptionLabel,
} from '../subscriptionPicker'
import type { PlayerSubscription } from '../types'

interface SubscriptionPickerProps {
  role: Role
  selected: PlayerSubscription | null
  onSelect: (subscription: PlayerSubscription) => void
}

/**
 * The role-scoped subscription switcher: a button showing the current subscription and a
 * modal with search and a 20-row pager. Admin reads `/admin/subscriptions` (any row);
 * reseller and client read only their own rows through their own endpoints.
 */
export default function SubscriptionPicker({
  role,
  selected,
  onSelect,
}: SubscriptionPickerProps) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const query = usePlayerSubscriptions(role, {
    page,
    pageSize: PLAYER_PICKER_PAGE_SIZE,
    search,
  })

  const openPicker = () => {
    setSearch('')
    setPage(1)
    setOpen(true)
  }
  const closePicker = () => setOpen(false)
  const total = query.data?.total ?? 0
  const totalPages = Math.max(1, Math.ceil(total / PLAYER_PICKER_PAGE_SIZE))
  const activePage = Math.min(Math.max(1, page), totalPages)

  const renderRow = (row: PlayerSubscription) => {
    const playableRow = hasPlaylistId(row.playlistId)
    const button = (
      <Button
        block
        type={selected?.id === row.id ? 'primary' : 'default'}
        disabled={!playableRow}
        className="player-picker-row__button"
        onClick={() => {
          onSelect(row)
          setOpen(false)
        }}
      >
        <Space orientation="vertical" size={2} style={{ width: '100%', textAlign: 'left' }}>
          <Space wrap size={6}>
            <Typography.Text strong>{subscriptionLabel(row)}</Typography.Text>
            <Tag style={{ marginInlineEnd: 0 }}>{t(`player.statuses.${row.status}`)}</Tag>
          </Space>
          <Typography.Text type="secondary">
            {playableRow
              ? `${t('player.picker.playlist')}: ${row.playlistId}`
              : t('player.picker.noPlaylist')}
          </Typography.Text>
        </Space>
      </Button>
    )

    return (
      <div key={row.id} className="player-picker-row">
        {playableRow ? button : hinted(t('player.picker.noPlaylist'), button)}
      </div>
    )
  }

  return (
    <>
      <Space size={4} wrap>
        <Button icon={<SwapOutlined />} onClick={openPicker}>
          {selected ? subscriptionLabel(selected) : t('player.picker.select')}
        </Button>
        {selected && hasPlaylistId(selected.playlistId) && (
          <Tag color="processing" style={{ marginInlineEnd: 0 }}>
            {t('player.picker.playlistReady')}
          </Tag>
        )}
      </Space>
      <Modal
        title={t('player.picker.title')}
        open={open}
        onCancel={closePicker}
        footer={null}
        width={560}
      >
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <Input
            allowClear
            aria-label={t('player.picker.searchLabel')}
            placeholder={t('player.picker.searchPlaceholder')}
            value={search}
            onChange={(event) => {
              setSearch(event.target.value)
              setPage(1)
            }}
          />
          {query.isError ? (
            <Alert
              type="error"
              showIcon
              title={messageForError(query.error, 'player.picker.loadFailed')}
              action={
                <Button size="small" onClick={() => void query.refetch()}>
                  {t('actions.retry')}
                </Button>
              }
            />
          ) : query.isPending ? (
            <div className="player-pane-loading">
              <Spin />
            </div>
          ) : (query.data?.items.length ?? 0) === 0 ? (
            <Typography.Text type="secondary">{t('player.picker.empty')}</Typography.Text>
          ) : (
            <div className="player-picker-list">
              {(query.data?.items ?? []).map(renderRow)}
            </div>
          )}
          <div className="player-picker-pager">
            <Space wrap size="small">
              <Button
                size="small"
                disabled={activePage <= 1}
                onClick={() => setPage(Math.max(1, activePage - 1))}
              >
                {t('player.picker.previous')}
              </Button>
              <Typography.Text type="secondary">
                {t('player.picker.page', {
                  page: activePage,
                  pages: totalPages,
                  total,
                })}
              </Typography.Text>
              <Button
                size="small"
                disabled={activePage >= totalPages}
                onClick={() => setPage(activePage + 1)}
              >
                {t('player.picker.next')}
              </Button>
            </Space>
          </div>
        </Space>
      </Modal>
    </>
  )
}
