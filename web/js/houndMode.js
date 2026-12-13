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

/**
 * FR-162, FR-161: what the Hound part of the TX panel shows (design D5). The switch row is shown while Hound mode is on or when the
 * stored setting asks for it; the notice (and with it the way to switch off) is always shown while Hound mode is on, whatever the
 * setting. The notice's second line depends on how the mode was started, so it is never wrong.
 *
 * @param {{houndActive: boolean, showHoundSwitch: boolean, clickStarted: boolean}} s
 * @returns {{rowShown: boolean, noticeShown: boolean, secondLine: string}}
 */
export function houndUiState({ houndActive, showHoundSwitch, clickStarted }) {
  return {
    rowShown:    houndActive || showHoundSwitch,
    noticeShown: houndActive,
    secondLine:  !houndActive ? '' : clickStarted ? HOUND_CLICK_STARTED_LINE : HOUND_MANUAL_LINE,
  };
}

/** The notice's second line for a mode started by a click on a Fox row (the second sentence is rule M2, provisional). */
export const HOUND_CLICK_STARTED_LINE = 'It switches off when this call ends. Double-clicking any other decode ends it.';

/** The notice's second line for a mode ticked by hand. */
export const HOUND_MANUAL_LINE = 'It switches off by itself after a completed QSO with a Fox.';

/**
 * The three Hound modes a row's actions depend on (design D3).
 * @param {{houndActive: boolean, clickStarted: boolean}} s
 * @returns {'off'|'manual'|'clickStarted'}
 */
export function houndModeKind({ houndActive, clickStarted }) {
  return !houndActive ? 'off' : clickStarted ? 'clickStarted' : 'manual';
}

/**
 * Whether the refusal line is cleared by a TX status render. A refused click-start leaves Hound mode OFF, and the reason must stay
 * readable then: it is cleared only when a new engagement starts (another partner while Hound mode is on); a pick, an Abort and
 * the switch clear it by hand.
 *
 * @param {{houndActive: boolean, partner: string|null, prevPartner: string|null}} s
 */
export function shouldClearHoundRefusal({ houndActive, partner, prevPartner }) {
  return houndActive && partner != null && partner !== prevPartner;
}

/**
 * The text of the confirmation dialog for a 409 requiresConfirmation. The daemon's questions (a worked Fox, leaving a QSO that has the
 * Fox's report) are questions already; the older validator reasons are statements and get the old question appended.
 * @param {string} reason
 */
export function confirmDialogText(reason) {
  return reason.includes('?') ? reason : `${reason}\n\nTransmit to this target anyway?`;
}
