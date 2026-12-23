/**
 * The group and decimal separators of one locale, read from `Intl.NumberFormat`.
 *
 * antd's `Statistic` defaults to English separators, so a Russian page would print `1,234`
 * instead of `1 234`. The helper is copied into this feature rather than imported from another
 * feature because features never reach across each other.
 */
export const separatorsOf = (locale: string): { group: string; decimal: string } => {
  const parts = new Intl.NumberFormat(locale).formatToParts(12345.6)
  const group = parts.find((part) => part.type === 'group')?.value ?? ','
  const decimal = parts.find((part) => part.type === 'decimal')?.value ?? '.'

  return { group, decimal }
}
