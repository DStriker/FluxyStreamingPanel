import { useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useNavigate, useParams } from 'react-router-dom'
import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Descriptions,
  Form,
  Input,
  Select,
  Skeleton,
  Space,
  Tag,
  Typography,
} from 'antd'
import { ArrowLeftOutlined, EditOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import {
  buildClientSubscriptionUpdate,
  clientAllowlistErrorKey,
  clientIdentifierErrorKey,
  clientIdentifierReasonKey,
  isClientIdentifierEditable,
} from '../../features/subscriptions/clientSubscriptionEdit'
import {
  useGenerateClientPlaylistId,
  useUpdateClientSubscription,
} from '../../features/subscriptions/hooks/mutations'
import { useClientSubscription } from '../../features/subscriptions/hooks/queries'
import {
  WHITELIST_ENTRY_MAX_LENGTH,
  WHITELIST_MAX_ENTRIES,
} from '../../features/subscriptions/subscriptionRules'
import type {
  ClientIdentifierEditCapability,
  ClientIdentifierEditField,
  ClientSubscriptionDetail,
  ClientSubscriptionUpdate,
} from '../../features/subscriptions/types'
import { useClientServerOptions } from '../../features/servers/hooks/queries'
import type { ClientServerOption } from '../../features/servers/types'
import { relativeExpiry } from '../../features/client-dashboard/expiry'
import { clientSubscriptionsPath } from '../../features/client-dashboard/links'
import { clientStatusTone } from '../../features/client-dashboard/usable'
import { useProfile } from '../../features/profile/hooks/queries'
import { formatTimestamp } from '../../utils/dateFormat'
import { ApiError, fieldErrors, messageForError, successTextFor } from '../../utils/http'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'

type MacIdentifierField = Exclude<ClientIdentifierEditField, 'playlistId'>
type AllowlistField = 'ipWhitelist' | 'userAgentWhitelist'
type AllowlistFormValues = Partial<Record<AllowlistField, string[]>>
type PreferredServerFormValues = { preferredServerId?: string }
type IspLockFormValues = { isIspLock?: boolean }

/**
 * One present service's playlist block: the current identifier is read-only and editable only
 * when the server capability says the plan supports the present service. The sole control is
 * Generate, which mints a value through the client endpoint and asks before replacing; there is
 * no manual entry, add, remove or clear.
 */
function PlaylistBlock({
  value,
  capability,
  saving,
  generating,
  onGenerate,
  onReplace,
}: {
  value: string
  capability: ClientIdentifierEditCapability
  saving: boolean
  generating: boolean
  onGenerate: () => Promise<string>
  onReplace: (playlistId: string) => Promise<void>
}) {
  const { t } = useTranslation()
  const { modal, message } = App.useApp()
  const [error, setError] = useState<string | null>(null)
  const editable = isClientIdentifierEditable(capability)

  const messageOf = (caught: unknown): string => {
    const fields = fieldErrors(caught instanceof ApiError ? caught.errors : null)
    const serverText = fields
      .flatMap((entry) => entry.errors)
      .filter((entry) => entry.length > 0)
      .join(' ')

    return serverText.length > 0 ? serverText : messageForError(caught)
  }

  const generate = async () => {
    if (!editable || saving || generating) return

    setError(null)

    try {
      const newPlaylistId = await onGenerate()

      modal.confirm({
        title: t('clientSubscriptionEdit.playlistReplaceTitle'),
        content: t('clientSubscriptionEdit.playlistReplaceBody', {
          oldPlaylistId: value,
          newPlaylistId,
        }),
        okText: t('clientSubscriptionEdit.playlistReplaceOk'),
        cancelText: t('clientSubscriptionEdit.cancel'),
        okButtonProps: { danger: true },
        // Cancelling leaves the stored identifier untouched: the mint wrote no subscription.
        onOk: async () => {
          try {
            await onReplace(newPlaylistId)
            setError(null)
          } catch (caught) {
            setError(messageOf(caught))
            message.error(messageForError(caught))
          }
        },
      })
    } catch (caught) {
      setError(messageOf(caught))
      message.error(messageForError(caught))
    }
  }

  return (
    <Card
      size="small"
      title={t('subscriptions.services.playlist')}
      extra={
        editable ? (
          <Button
            size="small"
            disabled={saving}
            loading={generating}
            onClick={() => void generate()}
          >
            {t('clientSubscriptionEdit.generatePlaylist')}
          </Button>
        ) : undefined
      }
    >
      <Space direction="vertical" size={6} style={{ width: '100%' }}>
        <Typography.Text code>{value}</Typography.Text>
        {!editable && (
          <Typography.Text type="secondary">
            {t(clientIdentifierReasonKey(capability.reason))}
          </Typography.Text>
        )}
        {error !== null && <Alert type="error" showIcon message={error} />}
      </Space>
    </Card>
  )
}

/**
 * One present MAC service's identifier block: read-only current value with the server
 * capability reason when editing is disabled, or an Edit affordance with a single-field form
 * when allowed. No input is drawn while disabled.
 */
function IdentifierEditBlock({
  field,
  label,
  value,
  capability,
  saving,
  onSave,
}: {
  field: MacIdentifierField
  label: string
  value: string
  capability: ClientIdentifierEditCapability
  saving: boolean
  onSave: (field: MacIdentifierField, value: string) => Promise<void>
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [editing, setEditing] = useState(false)
  const [form] = Form.useForm<Partial<Record<MacIdentifierField, string>>>()
  const editable = isClientIdentifierEditable(capability)

  useEffect(() => {
    if (!editing) return
    form.setFields([{ name: field, value, errors: [] }])
  }, [editing, field, value, form])

  const cancel = () => {
    form.resetFields()
    setEditing(false)
  }

  const run = async (rawValue: string) => {
    try {
      await onSave(field, rawValue)
      setEditing(false)
    } catch (error) {
      const fields = fieldErrors(error instanceof ApiError ? error.errors : null)

      if (fields.length > 0) {
        form.setFields(
          fields
            .filter((entry) => entry.name === field)
            .map((entry) => ({ name: field, errors: entry.errors })),
        )
      }

      message.error(messageForError(error))
    }
  }

  return (
    <Card
      size="small"
      title={label}
      extra={
        editable && !editing ? (
          <Button size="small" icon={<EditOutlined />} disabled={saving} onClick={() => setEditing(true)}>
            {t('clientSubscriptionEdit.edit')}
          </Button>
        ) : undefined
      }
    >
      {editing ? (
        <Form
          form={form}
          layout="vertical"
          validateTrigger="onSubmit"
          onFinish={(values) => void run(values[field] ?? '')}
        >
          <Form.Item
            name={field}
            style={{ marginBottom: 12 }}
            rules={[
              {
                validator: (_, raw: string | undefined) => {
                  const errorKey = clientIdentifierErrorKey(field, raw ?? '')

                  return errorKey
                    ? Promise.reject(new Error(t(errorKey)))
                    : Promise.resolve()
                },
              },
            ]}
          >
            <Input
              aria-label={label}
              maxLength={17}
              placeholder={t('clientSubscriptionEdit.macPlaceholder')}
            />
          </Form.Item>
          <Space>
            <Button type="primary" htmlType="submit" loading={saving}>
              {t('clientSubscriptionEdit.save')}
            </Button>
            <Button disabled={saving} onClick={cancel}>
              {t('clientSubscriptionEdit.cancel')}
            </Button>
          </Space>
        </Form>
      ) : (
        <Space direction="vertical" size={6} style={{ width: '100%' }}>
          <Typography.Text code>{value}</Typography.Text>
          {!editable && (
            <Typography.Text type="secondary">
              {t(clientIdentifierReasonKey(capability.reason))}
            </Typography.Text>
          )}
        </Space>
      )}
    </Card>
  )
}

/**
 * One editable allowlist block: read-only tags or "No restrictions" when not editing, or a
 * tag-select form whose empty array clears and whose Save sends only that allowlist field.
 */
function AllowlistEditBlock({
  field,
  kind,
  label,
  values,
  saving,
  onSave,
}: {
  field: AllowlistField
  kind: 'ip' | 'userAgent'
  label: string
  values: string[]
  saving: boolean
  onSave: (field: AllowlistField, entries: string[]) => Promise<void>
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [editing, setEditing] = useState(false)
  const [form] = Form.useForm<AllowlistFormValues>()

  useEffect(() => {
    if (!editing) return
    form.setFields([{ name: field, value: [...values], errors: [] }])
  }, [editing, field, values, form])

  const cancel = () => {
    form.resetFields()
    setEditing(false)
  }

  const handleFinish = async (formValues: AllowlistFormValues) => {
    try {
      await onSave(field, formValues[field] ?? [])
      setEditing(false)
    } catch (error) {
      const fields = fieldErrors(error instanceof ApiError ? error.errors : null)

      if (fields.length > 0) {
        form.setFields(
          fields
            .filter((entry) => entry.name === field)
            .map((entry) => ({ name: field, errors: entry.errors })),
        )
      }

      message.error(messageForError(error))
    }
  }

  return (
    <Card
      size="small"
      title={label}
      extra={
        !editing ? (
          <Button
            size="small"
            icon={<EditOutlined />}
            disabled={saving}
            onClick={() => setEditing(true)}
          >
            {t('clientSubscriptionEdit.edit')}
          </Button>
        ) : undefined
      }
    >
      {editing ? (
        <Form form={form} layout="vertical" validateTrigger="onSubmit" onFinish={handleFinish}>
          <Form.Item
            name={field}
            style={{ marginBottom: 12 }}
            rules={[
              {
                validator: (_, raw: string[] | undefined) => {
                  const errorKey = clientAllowlistErrorKey(kind, raw ?? [])

                  return errorKey
                    ? Promise.reject(
                        new Error(
                          t(errorKey, {
                            max: WHITELIST_MAX_ENTRIES,
                            maxLength: WHITELIST_ENTRY_MAX_LENGTH,
                          }),
                        ),
                      )
                    : Promise.resolve()
                },
              },
            ]}
          >
            <Select
              mode="tags"
              open={false}
              suffixIcon={null}
              aria-label={label}
              placeholder={t(
                kind === 'ip'
                  ? 'clientSubscriptionEdit.ipPlaceholder'
                  : 'clientSubscriptionEdit.userAgentPlaceholder',
              )}
            />
          </Form.Item>
          <Space>
            <Button type="primary" htmlType="submit" loading={saving}>
              {t('clientSubscriptionEdit.save')}
            </Button>
            <Button disabled={saving} onClick={cancel}>
              {t('clientSubscriptionEdit.cancel')}
            </Button>
          </Space>
        </Form>
      ) : values.length === 0 ? (
        <Typography.Text type="secondary">
          {t('clientSubscriptions.noRestrictions')}
        </Typography.Text>
      ) : (
        <Space size={4} wrap>
          {values.map((entry) => (
            <Tag key={entry} style={{ marginInlineEnd: 0 }}>
              {entry}
            </Tag>
          ))}
        </Space>
      )}
    </Card>
  )
}

/**
 * The preferred-server block: the current picker name (or "Any server") when browsing, or a
 * Select loaded from `GET /client/servers/options` with explicit Save/Cancel. Clearing the
 * Select maps to the server's `clearPreferredServer` flag; a failed option read disables the
 * picker with the server's sentence rather than drawing an empty silent list.
 */
function PreferredServerBlock({
  title,
  currentId,
  currentName,
  options,
  optionsLoading,
  optionsError,
  saving,
  onSave,
}: {
  title: string
  currentId: string | null
  currentName: string | null
  options: ClientServerOption[]
  optionsLoading: boolean
  optionsError: string | null
  saving: boolean
  onSave: (selectedId: string | null) => Promise<void>
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [editing, setEditing] = useState(false)
  const [form] = Form.useForm<PreferredServerFormValues>()

  const selectOptions: { value: string; label: string }[] = options.map((option) => ({
    value: option.id,
    label: option.name,
  }))

  if (currentId !== null && !options.some((option) => option.id === currentId)) {
    selectOptions.unshift({ value: currentId, label: currentName ?? currentId })
  }

  useEffect(() => {
    if (!editing) return
    form.setFields([{ name: 'preferredServerId', value: currentId ?? undefined, errors: [] }])
  }, [editing, currentId, form])

  const cancel = () => {
    form.resetFields()
    setEditing(false)
  }

  const handleFinish = async (values: PreferredServerFormValues) => {
    try {
      await onSave(values.preferredServerId ?? null)
      setEditing(false)
    } catch (error) {
      const fields = fieldErrors(error instanceof ApiError ? error.errors : null)
      const serverErrors = fields
        .filter(
          (entry) =>
            entry.name === 'preferredServerId' || entry.name === 'clearPreferredServer',
        )
        .flatMap((entry) => entry.errors)

      if (serverErrors.length > 0) {
        form.setFields([{ name: 'preferredServerId', errors: serverErrors }])
      }

      message.error(messageForError(error))
    }
  }

  return (
    <Card
      size="small"
      title={title}
      extra={
        !editing ? (
          <Button
            size="small"
            icon={<EditOutlined />}
            disabled={saving}
            onClick={() => setEditing(true)}
          >
            {t('clientSubscriptionEdit.edit')}
          </Button>
        ) : undefined
      }
    >
      {editing ? (
        <Form
          form={form}
          layout="vertical"
          validateTrigger="onSubmit"
          onFinish={(values) => void handleFinish(values)}
        >
          <Form.Item
            name="preferredServerId"
            style={{ marginBottom: 12 }}
            extra={optionsError ?? undefined}
            validateStatus={optionsError ? 'warning' : undefined}
          >
            <Select
              allowClear
              showSearch
              optionFilterProp="label"
              aria-label={title}
              loading={optionsLoading}
              disabled={optionsError !== null}
              options={selectOptions}
              placeholder={t('clientSubscriptions.preferredServerNone')}
            />
          </Form.Item>
          <Space>
            <Button type="primary" htmlType="submit" loading={saving}>
              {t('clientSubscriptionEdit.save')}
            </Button>
            <Button disabled={saving} onClick={cancel}>
              {t('clientSubscriptionEdit.cancel')}
            </Button>
          </Space>
        </Form>
      ) : (
        <Typography.Text>
          {currentName ?? t('clientSubscriptions.preferredServerNone')}
        </Typography.Text>
      )}
    </Card>
  )
}

/**
 * The admin-parity provider-lock block (`isIspLock`): a checkbox using the admin wording with
 * explicit Save/Cancel. The lock is enforced on public API requests using the provider from the
 * subscription's first successful public request.
 */
function IspLockBlock({
  title,
  checked,
  saving,
  onSave,
}: {
  title: string
  checked: boolean
  saving: boolean
  onSave: (value: boolean) => Promise<void>
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [editing, setEditing] = useState(false)
  const [form] = Form.useForm<IspLockFormValues>()

  useEffect(() => {
    if (!editing) return
    form.setFields([{ name: 'isIspLock', value: checked, errors: [] }])
  }, [editing, checked, form])

  const cancel = () => {
    form.resetFields()
    setEditing(false)
  }

  const handleFinish = async (values: IspLockFormValues) => {
    try {
      await onSave(values.isIspLock ?? false)
      setEditing(false)
    } catch (error) {
      const fields = fieldErrors(error instanceof ApiError ? error.errors : null)
      const serverErrors = fields
        .filter((entry) => entry.name === 'isIspLock')
        .flatMap((entry) => entry.errors)

      if (serverErrors.length > 0) {
        form.setFields([{ name: 'isIspLock', errors: serverErrors }])
      }

      message.error(messageForError(error))
    }
  }

  return (
    <Card
      size="small"
      title={title}
      extra={
        !editing ? (
          <Button
            size="small"
            icon={<EditOutlined />}
            disabled={saving}
            onClick={() => setEditing(true)}
          >
            {t('clientSubscriptionEdit.edit')}
          </Button>
        ) : undefined
      }
    >
      {editing ? (
        <Form
          form={form}
          layout="vertical"
          validateTrigger="onSubmit"
          onFinish={(values) => void handleFinish(values)}
        >
          <Form.Item name="isIspLock" valuePropName="checked" style={{ marginBottom: 8 }}>
            <Checkbox>{t('subscriptionsForm.ispLockLabel')}</Checkbox>
          </Form.Item>
          <Typography.Text type="secondary" style={{ display: 'block', marginBottom: 12 }}>
            {t('clientSubscriptions.providerLockHint')}
          </Typography.Text>
          <Space>
            <Button type="primary" htmlType="submit" loading={saving}>
              {t('clientSubscriptionEdit.save')}
            </Button>
            <Button disabled={saving} onClick={cancel}>
              {t('clientSubscriptionEdit.cancel')}
            </Button>
          </Space>
        </Form>
      ) : (
        <Space direction="vertical" size={4}>
          <Checkbox checked={checked} disabled>
            {t('subscriptionsForm.ispLockLabel')}
          </Checkbox>
          <Typography.Text type="secondary">
            {t('clientSubscriptions.providerLockHint')}
          </Typography.Text>
        </Space>
      )}
    </Card>
  )
}

/**
 * One of the client's own subscriptions, with the bounded self-service edit UX: playlist ids
 * are generated through the server (never typed), MAC identifiers can be replaced only when the
 * server capability says the plan supports the present service, the allowlists, preferred
 * server and stored provider lock are editable on every own row. Plan, expiry, owner, status,
 * country/STB locks and every other plan-owned field stay read-only; the title stays visible in
 * loading, missing and failed states.
 */
export default function SubscriptionPage(_props: { sectionKey: string }) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const session = useSession()
  const { id } = useParams()
  const { message } = App.useApp()
  const queryClient = useQueryClient()

  const subscriptionQuery = useClientSubscription(id)
  const updateSubscription = useUpdateClientSubscription()
  const generatePlaylistId = useGenerateClientPlaylistId()
  const serverOptionsQuery = useClientServerOptions()
  const profileQuery = useProfile()
  const timeZone = profileQuery.data?.timeZone ?? null
  const locale = i18n.resolvedLanguage ?? i18n.language
  const now = Date.now()
  const area = session ? areaForRole(session.role) : ''

  const backPath = clientSubscriptionsPath(area)
  const detail = subscriptionQuery.data
  const loadError = subscriptionQuery.isError
    ? messageForError(subscriptionQuery.error)
    : null

  const savePatch = async (patch: ClientSubscriptionUpdate | null) => {
    if (patch === null || id === undefined) return

    const answer = await updateSubscription.mutateAsync({ id, patch })
    message.success(successTextFor(answer))

    await queryClient.invalidateQueries({ queryKey: ['clientSubscription', id] })
    void queryClient.invalidateQueries({ queryKey: ['clientSubscriptions'] })
  }

  const saveIdentifier = async (field: ClientIdentifierEditField, rawValue: string) => {
    if (!detail) return
    await savePatch(buildClientSubscriptionUpdate(detail, { [field]: rawValue }))
  }

  const saveAllowlist = async (field: AllowlistField, entries: string[]) => {
    if (!detail) return
    await savePatch(buildClientSubscriptionUpdate(detail, { [field]: entries }))
  }

  const savePreferredServer = async (selectedId: string | null) => {
    if (!detail) return
    await savePatch(
      buildClientSubscriptionUpdate(detail, {
        preferredServerId: selectedId,
        clearPreferredServer: selectedId === null,
      }),
    )
  }

  const saveIspLock = async (value: boolean) => {
    if (!detail) return
    await savePatch(buildClientSubscriptionUpdate(detail, { isIspLock: value }))
  }

  const generatePlaylist = async () =>
    (await generatePlaylistId.mutateAsync({})).playlistId

  const expiryValue = (expireAt: string | null) => {
    if (expireAt === null) {
      return <Typography.Text type="secondary">{t('subscriptions.neverExpires')}</Typography.Text>
    }

    const relative = relativeExpiry(expireAt, now, locale)

    return (
      <Space size={6} wrap>
        <span>{formatTimestamp(expireAt, locale, timeZone)}</span>
        {relative !== null && (
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {relative}
          </Typography.Text>
        )}
      </Space>
    )
  }

  const renderServices = (subscription: ClientSubscriptionDetail) => (
    <Space direction="vertical" size={12} style={{ width: '100%' }}>
      {subscription.playlistId !== null && (
        <PlaylistBlock
          value={subscription.playlistId}
          capability={subscription.identifierEditing.playlist}
          saving={updateSubscription.isPending}
          generating={generatePlaylistId.isPending}
          onGenerate={generatePlaylist}
          onReplace={(newPlaylistId) => saveIdentifier('playlistId', newPlaylistId)}
        />
      )}
      {subscription.magMac !== null && (
        <IdentifierEditBlock
          field="magMac"
          label={t('subscriptions.services.mag')}
          value={subscription.magMac}
          capability={subscription.identifierEditing.mag}
          saving={updateSubscription.isPending}
          onSave={saveIdentifier}
        />
      )}
      {subscription.enigma2Mac !== null && (
        <IdentifierEditBlock
          field="enigma2Mac"
          label={t('subscriptions.services.enigma2')}
          value={subscription.enigma2Mac}
          capability={subscription.identifierEditing.enigma2}
          saving={updateSubscription.isPending}
          onSave={saveIdentifier}
        />
      )}
    </Space>
  )

  const hasServices =
    detail !== undefined &&
    (detail.playlistId !== null || detail.magMac !== null || detail.enigma2Mac !== null)

  return (
    <Card
      className="page-card"
      title={t('clientSubscriptions.detailTitle')}
      styles={{ title: { whiteSpace: 'nowrap' } }}
      extra={
        <Button
          icon={<ArrowLeftOutlined />}
          aria-label={t('clientSubscriptions.backToList')}
          href={backPath}
          onClick={(event) => {
            event.preventDefault()
            navigate(backPath)
          }}
        >
          {t('clientSubscriptions.backToList')}
        </Button>
      }
    >
      {subscriptionQuery.isPending ? (
        <Skeleton active paragraph={{ rows: 4 }} />
      ) : loadError || detail === undefined ? (
        <Alert
          type="error"
          showIcon
          message={loadError ?? t('clientSubscriptions.detailUnavailable')}
          action={
            <Button
              size="small"
              loading={subscriptionQuery.isFetching}
              onClick={() => void subscriptionQuery.refetch()}
            >
              {t('actions.retry')}
            </Button>
          }
        />
      ) : (
        <Space direction="vertical" size={16} style={{ width: '100%' }}>
          <Descriptions column={1} size="small" bordered>
            <Descriptions.Item label={t('clientSubscriptions.planLabel')}>
              {detail.tariffPlanName ?? t('subscriptions.noPlan')}
            </Descriptions.Item>
            <Descriptions.Item label={t('clientSubscriptions.columns.expiry')}>
              {expiryValue(detail.expireAt)}
            </Descriptions.Item>
            <Descriptions.Item label={t('clientSubscriptions.fields.status')}>
              <Tag color={clientStatusTone(detail.status)} style={{ marginInlineEnd: 0 }}>
                {t(`subscriptions.statuses.${detail.status}`)}
              </Tag>
            </Descriptions.Item>
          </Descriptions>

          {hasServices && (
            <div>
              <Typography.Title level={5} style={{ marginTop: 0 }}>
                {t('clientSubscriptions.servicesTitle')}
              </Typography.Title>
              {renderServices(detail)}
            </div>
          )}

          <div>
            <Typography.Title level={5} style={{ marginTop: 0 }}>
              {t('clientSubscriptions.accessTitle')}
            </Typography.Title>
            <Space direction="vertical" size={12} style={{ width: '100%' }}>
              <PreferredServerBlock
                title={t('clientSubscriptions.preferredServerTitle')}
                currentId={detail.preferredServerId}
                currentName={detail.preferredServerName}
                options={serverOptionsQuery.data ?? []}
                optionsLoading={serverOptionsQuery.isPending}
                optionsError={
                  serverOptionsQuery.isError
                    ? messageForError(serverOptionsQuery.error)
                    : null
                }
                saving={updateSubscription.isPending}
                onSave={savePreferredServer}
              />
              <IspLockBlock
                title={t('clientSubscriptions.providerLockTitle')}
                checked={detail.isIspLock}
                saving={updateSubscription.isPending}
                onSave={saveIspLock}
              />
            </Space>
          </div>

          <div>
            <Typography.Title level={5} style={{ marginTop: 0 }}>
              {t('clientSubscriptions.securityTitle')}
            </Typography.Title>
            <Space direction="vertical" size={12} style={{ width: '100%' }}>
              <AllowlistEditBlock
                field="ipWhitelist"
                kind="ip"
                label={t('clientSubscriptions.securityIpLabel')}
                values={detail.ipWhitelist}
                saving={updateSubscription.isPending}
                onSave={saveAllowlist}
              />
              <AllowlistEditBlock
                field="userAgentWhitelist"
                kind="userAgent"
                label={t('clientSubscriptions.securityUserAgentLabel')}
                values={detail.userAgentWhitelist}
                saving={updateSubscription.isPending}
                onSave={saveAllowlist}
              />
            </Space>
          </div>
        </Space>
      )}
    </Card>
  )
}
