// @ts-check
/**
 * FR-165: the callsign text filter of the decode list. DOM-free; display only (it never reaches the daemon).
 *
 * A decode is shown when it passes the existing decode filter AND `callsignFilterMatches` (design D1).
 */

import { tokenMatchesCallsign } from './decodeRowClasses.js';
import { isDecodeVisible } from './decodeFilter.js';

/** sessionStorage key of the filter text (kept per browser tab). */
export const CALLSIGN_FILTER_KEY = 'owsfz.callsignFilter';

/** Longest text the box accepts (the `maxlength` of the input). */
export const CALLSIGN_FILTER_MAX_LENGTH = 13;

/**
 * The text as the filter uses it: letters, digits and `/` only (anything else is dropped), upper-cased, cut to the
 * box's length. An empty result means "no filter".
 * @param {string|null|undefined} raw
 * @returns {string}
 */
export function normaliseFilterText(raw) {
  return String(raw ?? '')
    .toUpperCase()
    .replace(/[^A-Z0-9/]/g, '')
    .slice(0, CALLSIGN_FILTER_MAX_LENGTH);
}

/**
 * A word of a message as the filter compares it: without `<` and `>` and without a trailing `;`.
 * @param {string} word
 */
function cleanWord(word) {
  return word.replace(/[<>]/g, '').replace(/;$/, '');
}

/**
 * True when the decode row is to be shown for this text.
 *
 * - Empty text: everything matches.
 * - A row naming our own call (the `partner` test of the row highlight) always matches.
 * - Otherwise any word of the message that contains the text matches, ignoring case.
 *
 * @param {string} message  the decoded message
 * @param {string} text     the filter text (normalised or not)
 * @param {string} ownCall  our callsign ('' when unset)
 * @returns {boolean}
 */
export function callsignFilterMatches(message, text, ownCall) {
  const needle = normaliseFilterText(text);
  if (needle === '') return true;
  const words = message.toUpperCase().split(' ').map(cleanWord).filter(w => w !== '');
  const own = (ownCall ?? '').toUpperCase();
  if (own !== '' && words.some(w => tokenMatchesCallsign(w, own))) return true;
  return words.some(w => w.includes(needle));
}

/**
 * Whether a decode row is shown: it must pass the existing decode filter and the callsign text.
 * @param {any} decode  a decode with `message` (and the fields `isDecodeVisible` reads)
 * @param {any} decodeFilter
 * @param {string} text
 * @param {string} ownCall
 */
export function isRowVisible(decode, decodeFilter, text, ownCall) {
  return isDecodeVisible(decode, decodeFilter) && callsignFilterMatches(decode.message, text, ownCall);
}

/**
 * Reads the stored text; works when storage is missing or throws.
 * @param {{getItem: (k: string) => string|null}|null|undefined} storage
 * @returns {string}
 */
export function readCallsignFilter(storage) {
  try { return normaliseFilterText(storage?.getItem(CALLSIGN_FILTER_KEY)); } catch { return ''; }
}

/**
 * Stores the text (an empty text removes the key); a throwing storage is ignored.
 * @param {{setItem: (k: string, v: string) => void, removeItem?: (k: string) => void}|null|undefined} storage
 * @param {string} text
 */
export function writeCallsignFilter(storage, text) {
  try {
    const t = normaliseFilterText(text);
    if (t === '') storage?.removeItem?.(CALLSIGN_FILTER_KEY);
    else storage?.setItem(CALLSIGN_FILTER_KEY, t);
  } catch { /* storage blocked */ }
}

/**
 * The tooltip of the box while it is active (design D3).
 * @param {string} text
 */
export function callsignFilterTooltip(text) {
  return text === ''
    ? 'Show only decodes containing this text. Decodes that name you are always shown.'
    : `Showing only decodes containing "${text}". Decodes that name you are always shown. Esc or × clears.`;
}
