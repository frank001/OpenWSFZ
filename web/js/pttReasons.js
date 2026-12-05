/**
 * The sentences for a refused transmission (FR-136, spec C3). Pure; tested in pttReasons.test.js.
 * The rig interlock's reasons (rig-state-unknown, power-over-cap, power-unknown, mode-mismatch)
 * keep their own text, as does any reason this page does not know.
 *
 * @module pttReasons
 */

const SENTENCES = {
  'transmit-off': 'Transmitting is switched off in Settings',
  'cat-off': 'CAT is off: turn it on in Settings, CAT tab',
  'cat-not-connected': 'CAT is not connected',
  'cat-ptt-unsupported': "This radio's CAT PTT commands are not recognised: use the serial RTS/DTR method",
  'ptt-not-confirmed': 'The radio did not confirm PTT: nothing was transmitted',
  'output-device-missing': 'The TX audio device was not found: choose it again in Settings, Audio tab',
};

/** How the daemon starts the abort reason of a refused transmission. */
const REFUSED_PREFIX = 'Transmit refused: ';

/**
 * @param {string} reason A refusal reason code.
 * @param {string|null|undefined} [catReason] The daemon's current CAT failure sentence.
 * @returns {string|null} the sentence, or null when this page keeps the daemon's text.
 */
export function pttRefusalSentence(reason, catReason) {
  const sentence = Object.hasOwn(SENTENCES, reason) ? SENTENCES[reason] : null;
  if (sentence && reason === 'cat-not-connected' && catReason) return `${sentence}. ${catReason}`;
  return sentence;
}

/**
 * The text of a transcript abort line: a refused transmission in words, anything else unchanged.
 * @param {string} abortReason @param {string|null|undefined} [catReason]
 * @returns {string}
 */
export function describeAbortReason(abortReason, catReason) {
  if (!abortReason?.startsWith(REFUSED_PREFIX)) return abortReason;
  return pttRefusalSentence(abortReason.slice(REFUSED_PREFIX.length), catReason) ?? abortReason;
}
