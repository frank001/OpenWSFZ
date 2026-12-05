/**
 * Pure rules of the Settings page (tx-safety-sprint, FR-134, FR-137, FR-138). No DOM; tested in
 * settingsLogic.test.js.
 *
 * @module settingsLogic
 */

/**
 * `{[name]: current}` when the operator changed the value since the page loaded it, else `{}`.
 * A key that is not posted is kept as stored (the config POST is an overlay), so a page opened
 * before a change elsewhere cannot write its old value back.
 *
 * @param {string} name @param {unknown} loaded @param {unknown} current
 * @returns {Record<string, unknown>}
 */
export function changedSetting(name, loaded, current) {
  return JSON.stringify(loaded) === JSON.stringify(current) ? {} : { [name]: current };
}
