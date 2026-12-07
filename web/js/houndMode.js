// @ts-check
/**
 * Hound mode texts for the TX panel (FR-154, FR-155; issue #225 phase 3). DOM-free: main.js does the rendering.
 */

/** Why a Fox pick was refused, by the daemon's reason code. */
const REFUSALS = {
  'callsign-not-configured': 'Set your callsign and grid in Settings first.',
  'own-call-not-standard':   'Hound mode needs a standard callsign (no prefix or suffix).',
  'offset-below-1000-hz':    'Set the TX offset to 1000 Hz or higher, then pick the Fox again.',
  'offset-above-3000-hz':    'Set the TX offset to 3000 Hz or lower, then pick the Fox again.',
  'fox-not-identified':      'That decode does not name a Fox that can be called.',
  'hound-mode-off':          'Hound mode is off.',
  busy:                      'The previous engagement did not stop in time; pick the Fox again.',
};

/**
 * @param {string} reason
 * @returns {string}
 */
export function houndRefusalText(reason) {
  return REFUSALS[/** @type {keyof typeof REFUSALS} */ (reason)] ?? `Not started: ${reason}`;
}

/**
 * The three message rows of the TX panel in Hound mode. A Hound sends no 73.
 * @param {string} partner @param {string} callsign @param {string} grid
 * @returns {string[]}
 */
export function houndRowTexts(partner, callsign, grid) {
  return [
    `${partner} ${callsign} ${grid.slice(0, 4)}`,   // the call
    `${partner} ${callsign} R+00`,                   // the report
    '(a Hound sends no 73)',
  ];
}
