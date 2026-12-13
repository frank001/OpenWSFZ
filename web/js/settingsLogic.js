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

/** Marks a configured device the daemon does not list right now (FR-138). */
export const UNLISTED_DEVICE_SUFFIX = ' (not in the current device list)';

/**
 * The option to add so a configured device that is not listed stays selected, with the STORED
 * friendly name to post for it; null when no option is needed.
 *
 * @param {string|null|undefined} configuredId
 * @param {string|null|undefined} configuredName
 * @param {string[]} listedValues values of the options already in the select
 * @returns {{id: string, name: string|null, label: string}|null}
 */
export function unlistedDevice(configuredId, configuredName, listedValues) {
  if (!configuredId || listedValues.includes(configuredId)) return null;
  return { id: configuredId, name: configuredName ?? null, label: configuredId + UNLISTED_DEVICE_SUFFIX };
}

/**
 * The friendly name to post for a selected device. For the unlisted option it is the stored name,
 * never the option's label (the daemon finds the device again by that name).
 *
 * @param {string} selectedId '' when "(none)" is selected
 * @param {string|null|undefined} selectedLabel
 * @param {{id: string, name: string|null}|null} unlisted
 * @returns {string|null}
 */
export function deviceFriendlyName(selectedId, selectedLabel, unlisted) {
  if (!selectedId) return null;
  if (unlisted && selectedId === unlisted.id) return unlisted.name;
  return selectedLabel?.trim() || null;
}

/**
 * Whether the remote-access "restart required" warning is shown (FR-141): the daemon says a restart
 * is due, or the form differs from what the page loaded. Nothing is claimed before the page loaded.
 *
 * @param {boolean} restartDue status.remoteAccessRestartDue
 * @param {{enabled: boolean, passphrase: string}|null} loaded
 * @param {{enabled: boolean, passphrase: string}} current
 * @returns {boolean}
 */
export function remoteAccessWarningNeeded(restartDue, loaded, current) {
  if (!loaded) return false;
  return restartDue === true || loaded.enabled !== current.enabled || loaded.passphrase !== current.passphrase;
}
