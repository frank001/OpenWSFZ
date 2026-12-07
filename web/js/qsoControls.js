/**
 * Pure helpers of the QSO block (issues #313 and #314, FR-125 and FR-126): the Resend last button,
 * the STATE line, the "re-sent" transcript line and the duplicate-save text. No DOM, no network.
 * Tested in qsoControls.test.js.
 *
 * @module qsoControls
 */

/** How long after a completion a re-send is still allowed (the daemon's 2 minute linger). */
export const RESEND_LINGER_MS = 120000;

/** How long after a QSO ended a re-engage of the same partner is not a "new partner". */
export const SAME_PARTNER_WINDOW_MS = 120000;

const WAIT_STATES = new Set(['WaitReport', 'WaitRr73', 'WaitAnswer']);
const TX_STATES = new Set(['TxAnswer', 'TxReport', 'Tx73', 'TxCq', 'TxRr73']);

const STEP_TEXT = {
  TxAnswer: 'answering',
  WaitReport: 'waiting for the report',
  TxReport: 'sending the report',
  WaitRr73: 'waiting for RR73',
  Tx73: 'sending the final message',
  TxCq: 'calling CQ',
  WaitAnswer: 'waiting for an answer',
  TxRr73: 'sending RR73',
  QsoComplete: 'complete',
};

/**
 * The STATE line: the partner and the step.
 * @param {string} state @param {string|null} partner
 * @returns {string}
 */
export function stateLineText(state, partner) {
  if (!state || state === 'Idle') return 'Idle';
  const step = STEP_TEXT[state];
  if (!partner) return state;
  return step ? `Working ${partner} — ${step}` : `Working ${partner}`;
}

/**
 * The Resend last button: enabled only when the daemon would accept it (TX enabled, not keyed or
 * transmitting, a message exists, and either a Wait state or a completion within the linger), and
 * "armed for hh:mm:ssZ" until it fires.
 * @param {{autoAnswerEnabled: boolean, keying: boolean, state: string, lastTxMessage: string|null,
 *          lastCompletedAtMs: number|null, nowMs: number, armedForMs: number|null, role?: string}} s
 * @returns {{enabled: boolean, label: string, title: string}}
 */
export function resendButtonState(s) {
  const base = 'Resend last';
  if (s.role === 'hound') return { enabled: false, label: base, title: 'Not used in Hound mode' };   // FR-158
  if (s.armedForMs !== null && s.nowMs <= s.armedForMs + 1000) {
    const t = new Date(s.armedForMs).toISOString().slice(11, 19);
    return { enabled: false, label: `${base}: armed for ${t}Z`, title: 'Armed for the start of your next own slot' };
  }
  if (!s.autoAnswerEnabled) return { enabled: false, label: base, title: 'Enable TX first' };
  if (s.keying || TX_STATES.has(s.state)) return { enabled: false, label: base, title: 'Not while transmitting' };
  if (!s.lastTxMessage) return { enabled: false, label: base, title: 'Nothing has been sent yet' };
  const afterCompletion = s.state === 'Idle' && s.lastCompletedAtMs !== null
    && s.nowMs - s.lastCompletedAtMs <= RESEND_LINGER_MS;
  if (!(WAIT_STATES.has(s.state) || afterCompletion)) {
    return { enabled: false, label: base, title: 'Nothing to resend right now' };
  }
  return { enabled: true, label: `Resend: ${s.lastTxMessage}`, title: 'Send the last message again at the start of your next own slot' };
}

/**
 * Whether a change of partner appends a "partner-change" separator to the transcript. A QSO that
 * ended a moment ago and is engaged again with the SAME partner (a re-send) is not a new partner.
 * @param {string|null} partner @param {string|null} prevPartner
 * @param {{partner: string, atMs: number}|null} lastEnded  the partner of the QSO that last ended
 * @param {number} nowMs
 */
export function shouldAppendPartnerChange(partner, prevPartner, lastEnded, nowMs) {
  if (partner == null || partner === prevPartner) return false;
  if (lastEnded && lastEnded.partner === partner && nowMs - lastEnded.atMs <= SAME_PARTNER_WINDOW_MS) return false;
  return true;
}

/**
 * The transcript line of a `qsoResent` event.
 * @param {boolean} logged
 */
export function resentTranscriptText(logged) {
  return `RR73 re-sent (QSO ${logged ? 'already' : 'not yet'} logged)`;
}

/**
 * The question of the log dialog on a 409 duplicate.
 * @param {string} loggedAtIso
 */
export function duplicateDialogText(loggedAtIso) {
  const d = new Date(loggedAtIso);
  const t = Number.isNaN(d.getTime()) ? loggedAtIso : d.toISOString().slice(11, 19);
  return `Already logged at ${t}Z. Save another record?`;
}
