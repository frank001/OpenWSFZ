/**
 * Pure helpers of the Radio window and its button (issue #252 step 2, FR-122). No DOM, no network:
 * everything here is unit-tested in radioLogic.test.js.
 *
 * @module radioLogic
 */

/** Reason shown on the disabled Radio button (same text everywhere). */
export const RADIO_BUTTON_DISABLED_REASON =
  'Radio control needs CAT enabled with the rigctld link (Settings, Radio Hardware)';

/**
 * Whether the Radio button is enabled: only with `cat.enabled` true and `cat.rigModel` `"RigCtld"`
 * (the only link that can report the radio's state).
 * @param {{enabled?: boolean, rigModel?: string}|null|undefined} cat  the `cat` block of the config
 * @returns {{enabled: boolean, reason: string}}
 */
export function radioButtonState(cat) {
  const enabled = cat?.enabled === true && cat?.rigModel === 'RigCtld';
  return { enabled, reason: enabled ? '' : RADIO_BUTTON_DISABLED_REASON };
}

/**
 * S-meter text from Hamlib's STRENGTH (dB relative to S9): S0 to S9 in 6 dB steps, then S9 plus dB.
 * -54 is S0, -6 is S8, 0 is S9, 20 is S9+20; anything below -54 is S0. Never range-checks the input.
 * @param {number|null|undefined} db
 * @returns {string}  '' when there is no reading
 */
export function strengthToSUnits(db) {
  if (typeof db !== 'number' || !Number.isFinite(db)) return '';
  if (db >= 1) return `S9+${Math.round(db)}`;
  if (db >= 0) return 'S9';
  return `S${Math.max(0, Math.floor(9 + db / 6))}`;
}

/**
 * The allowed power range of the slider and number box: `[minWatts, min(maxWatts, capWatts)]`, or
 * `null` while the range is not yet known (the slider stays disabled until then).
 * @param {{minWatts?: number|null, maxWatts?: number|null}|null|undefined} power
 * @param {number|null|undefined} capWatts
 * @returns {{min: number, max: number}|null}
 */
export function powerLimits(power, capWatts) {
  const min = power?.minWatts;
  const max = power?.maxWatts;
  if (typeof min !== 'number' || typeof max !== 'number') return null;
  const top = typeof capWatts === 'number' ? Math.min(max, capWatts) : max;
  return top >= min ? { min, max: top } : null;
}

/**
 * Which tabs have anything to show. A tab with nothing supported is hidden. Transmit has the power
 * and the mode of step 1 (the three meters are only readable while keyed, so they never decide);
 * Receiver is shown when any receiver setting or the S-meter reported.
 * @param {any} controls  the `GET /api/v1/rig/controls` reply
 * @returns {{transmit: boolean, receiver: boolean}}
 */
export function visibleTabs(controls) {
  if (!controls?.canReport) return { transmit: false, receiver: false };
  const r = controls.receiver ?? {};
  const transmit = controls.power != null || (controls.modes?.length ?? 0) > 0;
  const receiver =
    r.preampOptions != null || r.attOptions != null || r.nb != null || r.nr != null ||
    r.afRange != null || r.rfRange != null || controls.meters?.strengthDb != null;
  return { transmit, receiver };
}

/**
 * Text of the not-connected banner, or '' when the controls can be used.
 * @param {any} controls
 * @returns {string}
 */
export function bannerText(controls) {
  if (!controls) return 'Waiting for the daemon…';
  if (!controls.connected) return 'CAT is not connected. Radio controls are disabled.';
  if (!controls.canReport) return 'This CAT link cannot report the radio state (rigctld is needed). Radio controls are disabled.';
  return '';
}
