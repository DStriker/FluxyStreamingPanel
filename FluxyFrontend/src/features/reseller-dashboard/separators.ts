/**
 * The group and decimal separators this language groups and prints numbers with.
 *
 * antd's `Statistic` defaults to English (`,` and `.`), so a Russian page that printed
 * `1,234` instead of `1 234` would be one more place the language switch visibly failed - and
 * a space is not a comma with a different shape, it is a different separator the formatter
 * has to be told about. The parts are read off the locale's own formatter rather than
 * tabulated here, so a locale this build has never seen still groups the way its readers
 * expect.
 *
 * It is the rule the admin dashboard applies inline; it lives at the feature root because
 * this feature may not import `features/dashboard`, and because a pure helper is reachable by
 * the unit test that a static render never reaches (the separators only matter once a number
 * arrives).
 *
 * The fallbacks cover a locale whose formatter answers no group or decimal part at all -
 * `12345.6` always has both in a working ICU build, but the lookup is `undefined`-capable
 * under `noUncheckedIndexedAccess` and a silent `undefined` separator would print `1undefined234`.
 */
export const separatorsOf = (locale: string): { group: string; decimal: string } => {
  const parts = new Intl.NumberFormat(locale).formatToParts(12345.6)

  return {
    group: parts.find((part) => part.type === 'group')?.value ?? ',',
    decimal: parts.find((part) => part.type === 'decimal')?.value ?? '.',
  }
}
