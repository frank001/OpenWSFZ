// @ts-check
/**
 * Decode-row highlight classification for the decode panel (`handleDecodes` in main.js).
 *
 * DOM-free: it only decides WHICH highlights apply; the caller adds the classes. Click handlers and the pointer
 * cursor stay with the row path in main.js.
 */

/**
 * Returns true if `token` matches `callsign` exactly or as a portable suffix
 * (e.g. "PD2FZ/P" matches callsign "PD2FZ").
 *
 * @param {string} token
 * @param {string} callsign
 * @returns {boolean}
 */
export function tokenMatchesCallsign(token, callsign) {
  return token === callsign || token.startsWith(callsign + '/');
}

/**
 * @typedef {object} DecodeRowContext
 * @property {string} txCallsign       the operator's callsign ('' when unset)
 * @property {string} role             current TX role ('caller' | 'answerer' | ...)
 * @property {string} state            current TX state ('WaitAnswer', ...)
 * @property {string} partnerSelect    the caller's partner-select mode ('None', ...)
 */

/**
 * #225 (FR-150): true when the tokens have the shape of a DXpedition (type 0.1) or ARRL RTTY Roundup (type 3) message:
 * a token ending in ';' ("RR73;" or "TU;"), or four to six tokens ending in an RST (529 to 599) and either a
 * four-digit serial or a state/province abbreviation (#343; any two or three letters here: the RST before it already
 * marks the form, and the daemon holds the exact list). Such a message is display only; it is never offered as a
 * responder to select.
 *
 * @param {string[]} tokens
 * @returns {boolean}
 */
export function isContestFormTokens(tokens) {
  if (tokens.some(t => t.endsWith(';'))) return true;
  const n = tokens.length;
  return n >= 4 && n <= 6 && /^5[2-9]9$/.test(tokens[n - 2]) && /^([0-9]{4}|[A-Z]{2,3})$/.test(tokens[n - 1]);
}

/**
 * Decides which highlight classes a decoded message gets.
 *
 * - `cq`: the message starts with `CQ ` (TX-D01).
 * - `partner`: any space-delimited token matches the operator's callsign.
 * - `responder`: Caller role, WaitAnswer, partner-select None, three or more tokens, and the first token is our
 *   callsign or its base callsign (the decoder may drop a `/P` suffix). Never for a DXpedition or RTTY Roundup text
 *   (#225): it is displayed and, naming us, highlighted as `partner`, but a click on it selects nobody.
 *
 * @param {string} message
 * @param {DecodeRowContext} ctx
 * @returns {{cq: boolean, partner: boolean, responder: boolean}}
 */
export function classifyDecodeRow(message, ctx) {
  const tokens = message.split(' ');
  const call = ctx.txCallsign;
  const base = call ? call.split('/')[0] : '';
  return {
    cq: message.startsWith('CQ '),
    partner: Boolean(call) && tokens.some(t => tokenMatchesCallsign(t, call)),
    responder: ctx.role === 'caller'
      && ctx.state === 'WaitAnswer'
      && ctx.partnerSelect === 'None'
      && tokens.length >= 3
      && Boolean(call)
      && (tokens[0] === call || tokens[0] === base)
      && !isContestFormTokens(tokens),
  };
}

/**
 * Adds the highlight classes `classifyDecodeRow` chose to a row.
 *
 * @param {{classList: {add: (...c: string[]) => void}}} tr
 * @param {{cq: boolean, partner: boolean, responder: boolean}} cls
 */
export function applyDecodeRowClasses(tr, cls) {
  if (cls.cq)        tr.classList.add('decode-cq');
  if (cls.partner)   tr.classList.add('decode-partner');
  if (cls.responder) tr.classList.add('decode-responder');
}
