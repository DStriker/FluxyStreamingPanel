import { describe, expect, it } from 'vitest'
import en from '../../../src/locales/en'
import ru from '../../../src/locales/ru'

/**
 * Every wire failure code the reload's `failedSources` list may carry has a translated label in
 * **both** bundles.
 *
 * The page translates a failure with `textForCode(failure.code)`, which reads a dynamic
 * `messages.api.<code>` key, and `probe:i18n` deliberately cannot see a template/dynamic key.
 * So this is the check that would otherwise be missing: a code with no sentence in one locale
 * reaches the visitor as the raw key string. The list is written literally here so a missing
 * entry in a locale bundle is a type error as well.
 */
const REFRESH_FAILURE_CODES = [
  'epg_refresh_invalid_url',
  'epg_refresh_blocked_target',
  'epg_refresh_unresolvable_target',
  'epg_refresh_http_failure',
  'epg_refresh_network_failure',
  'epg_refresh_timeout',
  'epg_refresh_unsupported_content_encoding',
  'epg_refresh_download_too_large',
  'epg_refresh_empty_payload',
  'epg_refresh_invalid_archive',
  'epg_refresh_decompressed_too_large',
  'epg_refresh_invalid_xml',
  'epg_refresh_too_many_programmes',
  'epg_refresh_persistence_failed',
  'epg_refresh_unexpected',
] as const

describe('EPG refresh failure codes against the locale bundles', () => {
  it('labels every failure code in both bundles with a non-empty generic sentence', () => {
    for (const code of REFRESH_FAILURE_CODES) {
      const enText: string = en.messages.api[code]
      const ruText: string = ru.messages.api[code]

      expect(enText.trim(), `en: ${code}`).not.toBe('')
      expect(ruText.trim(), `ru: ${code}`).not.toBe('')
    }
  })

  it('pins exactly the fifteen stable codes, all unique and prefixed', () => {
    expect(REFRESH_FAILURE_CODES).toHaveLength(15)
    expect(new Set(REFRESH_FAILURE_CODES).size).toBe(15)
    expect(REFRESH_FAILURE_CODES.every((code) => code.startsWith('epg_refresh_'))).toBe(true)
  })

  it('keeps the reload failure modal title and kept-data line in both bundles', () => {
    expect(en.epgSources.reloadFailedTitle.trim()).not.toBe('')
    expect(ru.epgSources.reloadFailedTitle.trim()).not.toBe('')
    expect(en.epgSources.reloadFailedKept.trim()).not.toBe('')
    expect(ru.epgSources.reloadFailedKept.trim()).not.toBe('')
  })
})
