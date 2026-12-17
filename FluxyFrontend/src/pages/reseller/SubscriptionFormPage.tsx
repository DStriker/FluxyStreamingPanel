import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { Alert, App, Button, Card, Form, Input, Select, Space, Spin, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import {
  PLAYLIST_ID_LENGTH,
  WHITELIST_ENTRY_MAX_LENGTH,
  WHITELIST_MAX_ENTRIES,
  isMac,
  isPlaylistId,
  replacesPlaylistId,
} from '../../features/subscriptions/subscriptionRules'
import type { ResellerSubscriptionValues } from '../../features/subscriptions/api'
import type { ResellerSubscriptionDetail, ResellerOwnerLookup } from '../../features/subscriptions/types'
import { formatTariffPlanDuration } from '../../features/tariff-plans/durationText'
import {
  useCreateResellerSubscription,
  useGenerateResellerPlaylistId,
  useUpdateResellerSubscription,
} from '../../features/subscriptions/hooks/mutations'
import {
  useResellerOwnerLookup,
  useResellerSubscription,
} from '../../features/subscriptions/hooks/queries'
import { useResellerTariffPlan, useResellerTariffPlans } from '../../features/tariff-plans/hooks/queries'
import { useResellerServerOptions } from '../../features/servers/hooks/queries'
import { useProfile } from '../../features/profile/hooks/queries'
import { useUnsavedChangesWarning } from '../../hooks/useUnsavedChangesWarning'
import { ApiError, fieldErrors, messageForError, successTextFor } from '../../utils/http'
import { areaForRole } from '../../utils/session'
import { useSession } from '../../utils/sessionContext'

/**
 * The add form's starting content - only the fields a plan does not own.
 *
 * Unlike the admin form there is no owner id, expiry, ceiling, format, bouquet or lock here: the
 * plan supplies every one of those, and the create contract has no member for them.
 */
const CREATE_VALUES: ResellerSubscriptionValues = {
  ownerUsername: '',
  tariffPlanId: null,
  playlistId: null,
  magMac: null,
  enigma2Mac: null,
  ipWhitelist: [],
  userAgentWhitelist: [],
  preferredServerId: null,
}

/** Every field this form draws, so a refusal can be cleared before the next attempt. */
const FIELD_NAMES: readonly (keyof ResellerSubscriptionValues)[] = [
  'ownerUsername',
  'tariffPlanId',
  'playlistId',
  'magMac',
  'enigma2Mac',
  'ipWhitelist',
  'userAgentWhitelist',
  'preferredServerId',
]

/** The debounce the owner lookup waits between the last keystroke and the request, in ms. */
const LOOKUP_DEBOUNCE_MS = 450

interface SubscriptionFormPageProps {
  /** The menu key this route carries, accepted and deliberately unread. */
  sectionKey: string
}

/**
 * The reseller's add and edit form for one subscription - one component behind
 * `subscriptions/add` and `subscriptions/{id}`.
 *
 * **The owner is a typed username, not a list.** There is no dropdown and no autocomplete
 * anywhere: the field resolves eagerly (debounced) to «Пользователь найден» / «Пользователь не
 * найден», and the plan control below stays disabled until the name is found. The lookup is UI
 * state; the create re-resolves the name, so the server remains the authority. A miss for an
 * administrator or another reseller is identical to a miss for an unknown name.
 *
 * **The plan is mandatory and locked to the owner.** It is filtered by the resolved owner (through
 * `/reseller/tariff-plans?ownerId=`), and everything it owns - expiry, cost, services, formats,
 * ceiling - is drawn as a read-only summary *as text*, never as disabled inputs. On edit the owner
 * and the plan are plain `Typography` text with no control at all, and the credit line is not drawn.
 *
 * The credit line above submit names the plan's cost and the caller's balance; a cost the balance
 * cannot cover disables submit with the reason, and a server `insufficient_credits` refusal is its
 * own message, naming no deduction.
 */
export default function SubscriptionFormPage(_props: SubscriptionFormPageProps) {
  const { id } = useParams()
  const isEdit = id !== undefined

  const navigate = useNavigate()
  const { t, i18n } = useTranslation()
  const { message, modal } = App.useApp()
  const session = useSession()
  const [form] = Form.useForm<ResellerSubscriptionValues>()

  const detailQuery = useResellerSubscription(id)
  const detail: ResellerSubscriptionDetail | null = detailQuery.data ?? null
  const loading = isEdit && detailQuery.isPending
  const loadError = isEdit && detailQuery.isError ? messageForError(detailQuery.error) : null

  const profileQuery = useProfile()
  const balance = profileQuery.data?.credits ?? null
  const canReadBalance = !profileQuery.isError

  const serversQuery = useResellerServerOptions()
  const serverOptions = useMemo(
    () => (serversQuery.data ?? []).map((server) => ({ value: server.id, label: server.name })),
    [serversQuery.data],
  )
  const serversError = serversQuery.isError ? messageForError(serversQuery.error) : null

  const create = useCreateResellerSubscription()
  const update = useUpdateResellerSubscription()
  const generatePlaylistId = useGenerateResellerPlaylistId()
  const submitting = create.isPending || update.isPending

  /**
   * The owner name the lookup is asked about, debounced.
   *
   * The typed value is watched, but the query is keyed by this debounced copy: a keystroke rewrites
   * `ownerTyped`, and only a quiet gap of `LOOKUP_DEBOUNCE_MS` promotes it to `ownerQuery` and asks
   * the server. A retype cancels the pending promotion, which is the "cancel on retype" the design
   * asks for - no request is made for a name the operator has already moved past.
   */
  const ownerTyped = (Form.useWatch('ownerUsername', form) as string | undefined) ?? ''
  const [ownerQuery, setOwnerQuery] = useState('')

  useEffect(() => {
    const trimmed = ownerTyped.trim()

    if (trimmed.length === 0) {
      setOwnerQuery('')
      return
    }

    const timer = setTimeout(() => setOwnerQuery(trimmed), LOOKUP_DEBOUNCE_MS)

    return () => clearTimeout(timer)
  }, [ownerTyped])

  const lookupQuery = useResellerOwnerLookup(ownerQuery)
  const lookup: ResellerOwnerLookup | null = lookupQuery.data ?? null
  const ownerFound = lookup?.found === true && ownerQuery === ownerTyped.trim()
  const ownerIsSelf = ownerFound && lookup?.userId !== null && lookup?.userId === session?.userId

  // The plans, filtered by the resolved owner once one is found. Disabled until then, so the
  // create form never offers a plan against an owner the plan may not be sold to.
  const plansQuery = useResellerTariffPlans({
    page: 1,
    pageSize: 1000,
    search: '',
    ownerId: lookup?.userId ?? null,
    sortBy: 'name',
    sortOrder: 'asc',
  })
  const plans = plansQuery.data?.items ?? []
  const plansError = plansQuery.isError ? messageForError(plansQuery.error) : null

  const tariffPlanId = (Form.useWatch('tariffPlanId', form) as string | undefined) ?? undefined
  const selectedPlanId = tariffPlanId ?? detail?.tariffPlanId ?? null

  // The read-only summary's detail. On create it is the chosen plan's full record; on edit it is the
  // plan the row already carries.
  const planDetailQuery = useResellerTariffPlan(isEdit ? detail?.tariffPlanId ?? null : selectedPlanId)
  const planDetail = planDetailQuery.data ?? null

  const [dirty, setDirty] = useState(false)
  const allowNavigation = useUnsavedChangesWarning(dirty)

  const area = session ? areaForRole(session.role) : ''
  const listPath = `${area}/subscriptions`

  const planCost = planDetail?.cost ?? null

  /** Whether the balance can pay for the selected plan - submit is disabled when it cannot. */
  const insufficientCredits =
    !isEdit && planCost !== null && balance !== null && planCost > balance

  useEffect(() => {
    if (!detail) return

    form.setFieldsValue({
      ownerUsername: detail.username,
      tariffPlanId: detail.tariffPlanId,
      playlistId: detail.playlistId,
      magMac: detail.magMac,
      enigma2Mac: detail.enigma2Mac,
      ipWhitelist: [...detail.ipWhitelist],
      userAgentWhitelist: [...detail.userAgentWhitelist],
      preferredServerId: detail.preferredServerId,
    })
  }, [detail, form])

  /** Mints a fresh playlist id and puts it in the field, asking first when it replaces one. */
  const generatePlaylist = () => {
    const current = form.getFieldValue('playlistId') as string | null | undefined

    const run = () => {
      void generatePlaylistId
        .mutateAsync({})
        .then((answer) => {
          form.setFields([{ name: 'playlistId', value: answer.playlistId, errors: [] }])
          setDirty(true)
        })
        .catch((error) => void message.error(messageForError(error)))
    }

    if (!replacesPlaylistId(current)) {
      run()
      return
    }

    modal.confirm({
      title: t('resellerSubscriptions.playlistRegenerateConfirmTitle'),
      content: t('resellerSubscriptions.playlistRegenerateConfirmBody', { playlistId: current }),
      okText: t('resellerSubscriptions.playlistRegenerateConfirmOk'),
      okButtonProps: { danger: true },
      cancelText: t('actions.cancel'),
      onOk: run,
    })
  }

  const handleFinish = async (values: ResellerSubscriptionValues) => {
    form.setFields(FIELD_NAMES.map((name) => ({ name, errors: [] })))

    // The owner must be resolved before a create: the field carries no `rules` validator (see its
    // note), so the guard lives here, where the found state is a fact rather than a stale message.
    if (!isEdit && !ownerFound) {
      message.error(t('resellerSubscriptionsForm.ownerRequired'))
      return
    }

    const held = form.getFieldsValue(true) as Partial<ResellerSubscriptionValues>

    // The plan is mandatory on create: the contract refuses a create without one, and the field may
    // be empty in the store if the operator never touched it after the owner resolved.
    if (!isEdit && (held.tariffPlanId ?? null) === null) {
      message.error(t('resellerSubscriptionsForm.planRequired'))
      return
    }

    const body: ResellerSubscriptionValues = {
      ...CREATE_VALUES,
      ...held,
      ownerUsername: (values.ownerUsername ?? '').trim(),
      tariffPlanId: held.tariffPlanId ?? null,
      preferredServerId: held.preferredServerId ?? null,
    }

    try {
      if (isEdit) {
        // On edit only the six own fields travel; the owner and the plan have no member in the
        // patch contract at all.
        const answer = await update.mutateAsync({
          id: id!,
          patch: {
            playlistId: body.playlistId ?? '',
            magMac: body.magMac ?? '',
            enigma2Mac: body.enigma2Mac ?? '',
            ipWhitelist: body.ipWhitelist,
            userAgentWhitelist: body.userAgentWhitelist,
            ...(body.preferredServerId
              ? { preferredServerId: body.preferredServerId }
              : { clearPreferredServer: true }),
          },
        })

        message.success(successTextFor(answer))
      } else {
        await create.mutateAsync({ values: body })

        // The success names the deduction: the operator just spent the plan's cost. The server's
        // own sentence for the code is the fallback if the plan cost did not resolve in time.
        message.success(
          t('resellerSubscriptionsForm.createdWithDeduction', { cost: planCost ?? 0 }),
        )
      }

      setDirty(false)
      allowNavigation()
      navigate(listPath)
    } catch (error) {
      const fields = fieldErrors(error instanceof ApiError ? error.errors : null)

      if (fields.length > 0) {
        form.setFields(
          fields.map((field) => ({
            name: field.name as keyof ResellerSubscriptionValues,
            errors: field.errors,
          })),
        )
      }

      // `insufficient_credits` is its own refusal: the request was well-formed and the balance is
      // the problem, so it gets its own message rather than a field-keyed validation sentence.
      if (error instanceof ApiError && error.code === 'insufficient_credits') {
        message.error(t('resellerSubscriptionsForm.insufficientCredits'))
        return
      }

      message.error(messageForError(error))
    }
  }

  if (loading) {
    return (
      <Card>
        <Spin />
      </Card>
    )
  }

  if (loadError) {
    return (
      <Card>
        <Alert
          type="error"
          showIcon
          message={loadError}
          action={<Button onClick={() => navigate(listPath)}>{t('resellerSubscriptions.backToList')}</Button>}
        />
      </Card>
    )
  }

  const roleWord = (role: ResellerOwnerLookup['role']): string =>
    role ? t(`profile.roles.${role}`) : ''

  /** The owner line: idle, loading, found (green) or not-found, with the error retry state. */
  const ownerStatus = (() => {
    if (ownerTyped.trim().length === 0) {
      return <Typography.Text type="secondary">{t('resellerSubscriptionsForm.ownerIdle')}</Typography.Text>
    }

    if (lookupQuery.isError) {
      return (
        <Space direction="vertical" size={0}>
          <Typography.Text type="danger">{t('resellerSubscriptionsForm.ownerLookupError')}</Typography.Text>
          <Button size="small" onClick={() => void lookupQuery.refetch()}>
            {t('actions.retry')}
          </Button>
        </Space>
      )
    }

    if (lookupQuery.isFetching || ownerQuery !== ownerTyped.trim()) {
      return <Typography.Text type="secondary">{t('resellerSubscriptionsForm.ownerLoading')}</Typography.Text>
    }

    if (lookup?.found) {
      const hint = ownerIsSelf
        ? t('resellerSubscriptionsForm.ownerFoundSelf')
        : t('resellerSubscriptionsForm.ownerFoundHint', {
            username: lookup.username ?? '',
            roleWord: roleWord(lookup.role),
          })

      return (
        <Space direction="vertical" size={0}>
          <Typography.Text type="success">{t('resellerSubscriptionsForm.ownerFound')}</Typography.Text>
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {hint}
          </Typography.Text>
        </Space>
      )
    }

    return (
      <Space direction="vertical" size={0}>
        <Typography.Text type="danger">{t('resellerSubscriptionsForm.ownerNotFound')}</Typography.Text>
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {t('resellerSubscriptionsForm.ownerNotFoundHint')}
        </Typography.Text>
      </Space>
    )
  })()

  /** The plan summary as text: duration, cost, services, formats, bouquets and the ceiling. */
  const planSummary = (() => {
    if (!planDetail) {
      return <Typography.Text type="secondary">{t('resellerSubscriptionsForm.summaryEmpty')}</Typography.Text>
    }

    const services: string[] = []
    if (planDetail.supportsM3u) services.push(t('tariffPlans.delivery.m3u'))
    if (planDetail.supportsMag) services.push(t('tariffPlans.delivery.mag'))
    if (planDetail.supportsEnigma2) services.push(t('tariffPlans.delivery.enigma2'))

    const formats: string[] = []
    if (planDetail.outputMpegTs) formats.push(t('tariffPlans.formats.mpegTs'))
    if (planDetail.outputHls) formats.push(t('tariffPlans.formats.hls'))

    const row = (label: string, value: string) => (
      <Space size={6} key={label} style={{ display: 'flex', lineHeight: 1.6 }}>
        <Typography.Text type="secondary" style={{ minWidth: 140 }}>
          {label}
        </Typography.Text>
        <Typography.Text>{value}</Typography.Text>
      </Space>
    )

    return (
      <Space direction="vertical" size={2} style={{ width: '100%' }}>
        {row(
          t('resellerSubscriptionsForm.summaryDuration'),
          formatTariffPlanDuration(
            planDetail.durationValue,
            planDetail.durationUnit,
            i18n.resolvedLanguage,
          ),
        )}
        {row(
          t('resellerSubscriptionsForm.summaryCost'),
          t('resellerSubscriptionsForm.summaryCredits', { count: planDetail.cost }),
        )}
        {row(t('resellerSubscriptionsForm.summaryServices'), services.join(' · ') || '—')}
        {row(t('resellerSubscriptionsForm.summaryFormats'), formats.join(' · ') || '—')}
        {row(
          t('resellerSubscriptionsForm.summaryBouquets'),
          planDetail.bouquetNames.join(' · ') || '—',
        )}
        {row(
          t('resellerSubscriptionsForm.summaryConnections'),
          planDetail.maxConnections === 0
            ? t('resellerSubscriptionsForm.summaryUnlimited')
            : String(planDetail.maxConnections),
        )}
      </Space>
    )
  })()

  return (
    <Card title={t(isEdit ? 'resellerSubscriptions.editTitle' : 'resellerSubscriptions.addTitle')}>
      <Form<ResellerSubscriptionValues>
        form={form}
        layout="vertical"
        initialValues={CREATE_VALUES}
        onFinish={handleFinish}
        onValuesChange={() => setDirty(true)}
        style={{ maxWidth: 720 }}
      >
        {detail && (
          <Form.Item label={t('resellerSubscriptionsForm.idLabel')}>
            <Typography.Text code copyable={{ text: detail.id }}>
              {detail.id}
            </Typography.Text>
          </Form.Item>
        )}

        {/* The owner. A typed username with a found line; on edit a plain text, with no control at
            all - the owner can never be changed after creation. */}
        {isEdit ? (
          <Form.Item label={t('resellerSubscriptionsForm.ownerLabel')}>
            <Typography.Text>{detail?.username ?? ''}</Typography.Text>
          </Form.Item>
        ) : (
          <Form.Item
            name="ownerUsername"
            label={t('resellerSubscriptionsForm.ownerLabel')}
            // No `rules` validator here on purpose: the found/not-found state comes from a debounced
            // query, which antd's validation does not re-run when it flips, so a `rules` message would
            // stick under the field after the name resolved. The five states are drawn by the
            // `validateStatus`/`extra` pair below, and `handleFinish` refuses a create whose owner is
            // not found, so the guard is still there - just not as a stale sentence.
            extra={ownerStatus}
            validateStatus={
              ownerTyped.trim().length === 0 ? undefined : ownerFound ? 'success' : 'error'
            }
            hasFeedback
          >
            <Input placeholder={t('resellerSubscriptionsForm.ownerPlaceholder')} autoComplete="off" />
          </Form.Item>
        )}

        {/* The plan: a required picker on create, disabled until the owner is found and filtered by
            it; a plain text on edit. */}
        {isEdit ? (
          <Form.Item label={t('resellerSubscriptionsForm.planLabel')}>
            <Typography.Text>{detail?.tariffPlanName ?? t('resellerSubscriptions.noPlan')}</Typography.Text>
          </Form.Item>
        ) : (
          <Form.Item
            name="tariffPlanId"
            label={t('resellerSubscriptionsForm.planLabel')}
            rules={[{ required: true, message: t('resellerSubscriptionsForm.planRequired') }]}
            extra={
              plansError ??
              (ownerFound ? undefined : t('resellerSubscriptionsForm.planWaitingOwner'))
            }
            validateStatus={plansError ? 'warning' : undefined}
          >
            <Select
              allowClear
              showSearch
              disabled={!ownerFound || plansError !== null}
              options={plans.map((plan) => ({ value: plan.id, label: plan.name }))}
              placeholder={
                ownerFound && plans.length === 0
                  ? t('resellerSubscriptionsForm.planNoneAvailable')
                  : t('resellerSubscriptionsForm.planPlaceholder')
              }
              optionFilterProp="label"
              onChange={() => setDirty(true)}
            />
          </Form.Item>
        )}

        {/* The read-only plan summary, as text. */}
        <Form.Item label={t('resellerSubscriptionsForm.summaryTitle')}>{planSummary}</Form.Item>

        {/* The preferred server. A failed read disables the picker rather than leaving it silent. */}
        <Form.Item
          name="preferredServerId"
          label={t('resellerSubscriptionsForm.preferredServerLabel')}
          extra={serversError ?? t('resellerSubscriptionsForm.preferredServerHint')}
          validateStatus={serversError ? 'warning' : undefined}
        >
          <Select
            allowClear
            showSearch
            optionFilterProp="label"
            options={serverOptions}
            placeholder={t('resellerSubscriptionsForm.preferredServerNone')}
            disabled={serversError !== null}
          />
        </Form.Item>

        <Form.Item
          name="playlistId"
          label={t('resellerSubscriptionsForm.playlistIdLabel')}
          rules={[
            {
              validator: (_, value: string | null | undefined) => {
                if (value !== null && value !== undefined && value !== '' && !isPlaylistId(value)) {
                  return Promise.reject(new Error(t('resellerSubscriptionsForm.playlistIdInvalid')))
                }

                return Promise.resolve()
              },
            },
          ]}
          extra={t('resellerSubscriptionsForm.playlistIdHint')}
        >
          <Input maxLength={PLAYLIST_ID_LENGTH} style={{ fontFamily: 'monospace' }} />
        </Form.Item>

        <Form.Item style={{ marginTop: -12 }}>
          <Button
            disabled={generatePlaylistId.isPending}
            loading={generatePlaylistId.isPending}
            onClick={generatePlaylist}
          >
            {t('resellerSubscriptionsForm.generatePlaylistId')}
          </Button>
        </Form.Item>

        <Form.Item
          name="magMac"
          label={t('resellerSubscriptionsForm.magLabel')}
          rules={[
            {
              validator: (_, value: string | null | undefined) => {
                if (value !== null && value !== undefined && value !== '' && !isMac(value)) {
                  return Promise.reject(new Error(t('resellerSubscriptionsForm.magInvalid')))
                }

                return Promise.resolve()
              },
            },
          ]}
        >
          <Input placeholder="AA:BB:CC:DD:EE:FF" />
        </Form.Item>

        <Form.Item
          name="enigma2Mac"
          label={t('resellerSubscriptionsForm.enigma2Label')}
          rules={[
            {
              validator: (_, value: string | null | undefined) => {
                if (value !== null && value !== undefined && value !== '' && !isMac(value)) {
                  return Promise.reject(new Error(t('resellerSubscriptionsForm.enigma2Invalid')))
                }

                return Promise.resolve()
              },
            },
          ]}
        >
          <Input placeholder="AA:BB:CC:DD:EE:FF" />
        </Form.Item>

        <Form.Item
          name="ipWhitelist"
          label={t('resellerSubscriptionsForm.ipWhitelistLabel')}
          extra={t('resellerSubscriptionsForm.ipWhitelistHint', { max: WHITELIST_MAX_ENTRIES })}
          rules={[
            {
              validator: (_, value: string[] | undefined) => {
                const entries = (value ?? []).filter((entry) => entry.trim().length > 0)

                if (entries.length > WHITELIST_MAX_ENTRIES) {
                  return Promise.reject(
                    new Error(
                      t('resellerSubscriptionsForm.ipWhitelistHint', { max: WHITELIST_MAX_ENTRIES }),
                    ),
                  )
                }

                const parsed = entries.every((entry) => isIpEntry(entry))

                return parsed
                  ? Promise.resolve()
                  : Promise.reject(new Error(t('resellerSubscriptionsForm.ipWhitelistInvalid')))
              },
            },
          ]}
        >
          <Select mode="tags" open={false} suffixIcon={null} placeholder="192.168.1.0/24" />
        </Form.Item>

        <Form.Item
          name="userAgentWhitelist"
          label={t('resellerSubscriptionsForm.userAgentWhitelistLabel')}
          extra={t('resellerSubscriptionsForm.userAgentWhitelistHint', { max: WHITELIST_MAX_ENTRIES })}
          rules={[
            {
              validator: (_, value: string[] | undefined) => {
                const entries = (value ?? []).filter((entry) => entry.trim().length > 0)

                if (entries.length > WHITELIST_MAX_ENTRIES) {
                  return Promise.reject(
                    new Error(
                      t('resellerSubscriptionsForm.userAgentWhitelistHint', {
                        max: WHITELIST_MAX_ENTRIES,
                      }),
                    ),
                  )
                }

                const valid = entries.every(
                  (entry) => entry.length > 0 && entry.length <= WHITELIST_ENTRY_MAX_LENGTH,
                )

                return valid
                  ? Promise.resolve()
                  : Promise.reject(
                      new Error(
                        t('resellerSubscriptionsForm.userAgentWhitelistInvalid', {
                          max: WHITELIST_ENTRY_MAX_LENGTH,
                        }),
                      ),
                    )
              },
            },
          ]}
        >
          <Select mode="tags" open={false} suffixIcon={null} placeholder="Mozilla/5.0" />
        </Form.Item>

        {/* The credit line above submit - create only: an edit spends nothing. */}
        {!isEdit && (
          <Form.Item>
            <Space direction="vertical" size={2}>
              <Typography.Text>
                {planCost !== null && balance !== null
                  ? t('resellerSubscriptionsForm.creditLine', { cost: planCost, balance })
                  : canReadBalance
                    ? t('resellerSubscriptionsForm.summaryEmpty')
                    : t('resellerSubscriptionsForm.noBalance')}
              </Typography.Text>
              {insufficientCredits && (
                <Typography.Text type="danger">
                  {t('resellerSubscriptionsForm.insufficientCredits')}
                </Typography.Text>
              )}
            </Space>
          </Form.Item>
        )}

        <Form.Item style={{ marginTop: 24 }}>
          <Space>
            <Button
              type="primary"
              htmlType="submit"
              loading={submitting}
              disabled={insufficientCredits}
            >
              {t(isEdit ? 'resellerSubscriptions.save' : 'resellerSubscriptions.create')}
            </Button>
            <Button disabled={submitting} onClick={() => navigate(listPath)}>
              {t('resellerSubscriptions.backToList')}
            </Button>
          </Space>
        </Form.Item>
      </Form>
    </Card>
  )
}

/**
 * Whether a whitelist entry is an IP address or a CIDR range.
 *
 * A shape check rather than a parser: the browser has no address type, and the server's own
 * normalizer is the authority. What this catches is the typo a form can catch - a value with no
 * dots or colons in it - so the operator learns before the wire instead of after.
 */
function isIpEntry(value: string): boolean {
  const trimmed = value.trim()
  const [address, prefix] = trimmed.split('/')

  if (prefix !== undefined && !/^\d{1,3}$/.test(prefix)) return false

  if (/^\d{1,3}(\.\d{1,3}){3}$/.test(address ?? '')) return true

  return /^[0-9a-f]*:[0-9a-f:]*$/i.test(address ?? '') && (address ?? '').includes(':')
}
