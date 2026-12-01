/**
 * **The colour of an activity tag**, as antd's `Tag` names it: green for an attempt that
 * worked, red for one that was refused.
 *
 * `isSuccess` is the stored fact and the only input - it is deliberately not derived from the
 * record type, because the same type has both outcomes (`login` succeeds and `login` fails)
 * and the two rows mean different things. The rule is copied from
 * `features/user-logs/recordTone.ts` rather than imported: a feature imports neither another
 * feature nor a page, and this is a nine-line rule.
 *
 * The refusal is `'error'` and not `'danger'`. `Tag`'s `color` takes the status names
 * `success | processing | error | default | warning` plus the preset and hex colours;
 * `'danger'` is a `Typography.Text` type, and on a `Tag` it is an unknown string with no
 * colour class behind it - the failure row would draw grey, not red. The return type names
 * the two status values, so an invalid word is a compile error rather than a silent grey tag.
 *
 * It is a module of its own rather than a page-level helper because `probe:render` never
 * reaches a row `render`: every static render lands before the first answer, so a wrong
 * mapping would keep compiling. The unit test under `tests/features/reseller-dashboard/`
 * pins it without a DOM.
 */
export const activityTone = (row: { isSuccess: boolean }): 'success' | 'error' =>
  row.isSuccess ? 'success' : 'error'
