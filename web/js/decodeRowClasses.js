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
 * FR-160: true when the tokens are a DXpedition (type 0.1) message, by exactly the test the daemon uses,
 * `QsoMessageParsing.TrySplitDxpedition` (src/OpenWSFZ.Daemon/QsoMessageParsing.cs): exactly 5 tokens, the second is
 * exactly `RR73;` (case-sensitive), the fourth is at least 3 characters long, starts with `<` and ends with `>`
 * (the Fox's hashed call). If this and the C# test ever differ, the page would mark rows the daemon refuses, or the other
 * way round: change them together. Narrower than `isContestFormTokens`: RTTY Roundup rows are NOT Fox rows.
 *
 * @param {string[]} tokens  the message split on spaces, empty entries removed
 * @returns {boolean}
 */
export function isFoxRowTokens(tokens) {
  return tokens.length === 5
    && tokens[1] === 'RR73;'
    && tokens[3].length >= 3
    && tokens[3][0] === '<'
    && tokens[3][tokens[3].length - 1] === '>';
}

/**
 * What a Fox row is, for the marking and for the click (design D1).
 * - `unresolved`: the hash is `<...>` (the daemon's `TryIdentifyFox` refuses it).
 * - `signOff`: the first call is ours or our base call: the Fox signing us off (FR-157). Calling it again would call the same Fox.
 * - `callable`: neither of the two.
 *
 * @param {string} message
 * @param {string} callsign  our call ('' when unset)
 * @returns {{fox: boolean, callable: boolean, unresolved: boolean, signOff: boolean}}
 */
export function foxRowInfo(message, callsign) {
  const tokens = message.trim().split(' ').filter(t => t !== '');
  if (!isFoxRowTokens(tokens)) return { fox: false, callable: false, unresolved: false, signOff: false };
  const inner = tokens[3].slice(1, -1);
  const unresolved = inner === '' || /^\.+$/.test(inner);
  const base = callsign ? callsign.split('/')[0] : '';
  const signOff = Boolean(callsign) && (tokenMatchesCallsign(tokens[0], callsign) || tokens[0] === base);
  return { fox: true, callable: !unresolved && !signOff, unresolved, signOff };
}

/**
 * The tooltip of a Fox row (design D4), or '' for any other row.
 * @param {{fox: boolean, foxCallable: boolean, foxUnresolved: boolean, foxSignOff: boolean}} cls
 */
export function foxRowTitle(cls) {
  if (!cls.fox) return '';
  if (cls.foxUnresolved) return 'DXpedition Fox; its call has not been received in full yet.';
  if (cls.foxSignOff)    return 'DXpedition Fox, signing off with you.';
  return 'DXpedition Fox (FT8 DXpedition mode). Double-click to call it; Hound mode switches on for this call and off again when it ends.';
}

/** OSD-ACT (FR-181): the tag on a row that failed the live test, and its tooltip. */
export const UNCONFIRMED_TAG = 'unconf';
export const UNCONFIRMED_TITLE =
  'Unconfirmed: a weak-signal rescue decode that nothing heard earlier backs up, so it may be wrong. It is not sent anywhere and cannot be answered or selected.';

/**
 * OSD-ACT (FR-181): whether a decode is one the operator may see but not act on (the daemon's `osdUnconfirmed`, sent only when true).
 * @param {{osdUnconfirmed?: boolean}|null|undefined} decode
 */
export const isUnconfirmedRow = (decode) => decode?.osdUnconfirmed === true;

/** The tooltip of the "worked" tag (design D5a). */
export const WORKED_TAG_TITLE =
  'Already in your log on this band. A Fox counts one QSO per band; calling it again takes a slot from another Hound.';

/**
 * FR-163: whether a Fox row gets the "worked" tag: a Fox row with a resolved Fox call whose decode says the contact is already in the
 * log on this band. Never on an unresolved Fox row (no call) and never on a row that is not a Fox row (they have the Ctc column).
 *
 * @param {{fox: boolean, foxUnresolved: boolean}} cls
 * @param {{contact?: string}|null|undefined} workedBefore  the decode's `workedBefore`
 */
export function showWorkedTag(cls, workedBefore) {
  return cls.fox && !cls.foxUnresolved && workedBefore?.contact === 'thisBand';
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
 * - `fox` (FR-160): a DXpedition (type 0.1) message. `foxCallable`: and its Fox call is resolved and the first call is not ours.
 *   `foxUnresolved` and `foxSignOff` say which of the two it is not. A Fox row that names us is both `fox` and `partner`.
 *
 * @returns {{cq: boolean, partner: boolean, responder: boolean, fox: boolean, foxCallable: boolean, foxUnresolved: boolean, foxSignOff: boolean}}
 */
export function classifyDecodeRow(message, ctx) {
  const tokens = message.split(' ');
  const call = ctx.txCallsign;
  const base = call ? call.split('/')[0] : '';
  const fox = foxRowInfo(message, call);
  return {
    fox: fox.fox,
    foxCallable: fox.callable,
    foxUnresolved: fox.unresolved,
    foxSignOff: fox.signOff,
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
 * @param {{cq: boolean, partner: boolean, responder: boolean, fox?: boolean}} cls
 */
export function applyDecodeRowClasses(tr, cls) {
  if (cls.fox)       tr.classList.add('decode-fox');
  if (cls.cq)        tr.classList.add('decode-cq');
  if (cls.partner)   tr.classList.add('decode-partner');
  if (cls.responder) tr.classList.add('decode-responder');
}
