/**
 * Reading the colour tokens from script (FR-146): the canvas drawing and the waterfall colour table
 * take their colours from the same CSS custom properties as the rest of the page. Tested in
 * paletteTokens.test.js.
 *
 * @module paletteTokens
 */

import { DEFAULT_STOPS } from './waterfallHistory.js';

/**
 * Returns a function that gives a token's value. Values are kept once read; an empty answer (the
 * style sheet not applied yet) is asked again next time.
 *
 * @param {() => {getPropertyValue: (name: string) => string}} [style]
 * @returns {(name: string) => string}
 */
export function createTokenReader(style = () => getComputedStyle(document.documentElement)) {
  const seen = new Map();
  return (name) => {
    let value = seen.get(name);
    if (!value) {
      value = style().getPropertyValue(name).trim();
      if (value) seen.set(name, value);
    }
    return value;
  };
}

/**
 * The red, green and blue of a colour written as #rgb, #rrggbb, #rrggbbaa or rgba(r, g, b, a);
 * null for anything else. Alpha is ignored: the waterfall is opaque.
 *
 * @param {string} text
 * @returns {[number, number, number]|null}
 */
export function parseColour(text) {
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$/i.exec(text ?? '');
  if (hex) {
    const h = hex[1].length === 3 ? [...hex[1]].map((c) => c + c).join('') : hex[1];
    return [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
  }
  const rgba = /^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*(?:0|1|0?\.\d+)\s*)?\)$/i.exec(text ?? '');
  if (!rgba) return null;
  const parts = rgba.slice(1, 4).map(Number);
  return parts.every((p) => p <= 255) ? parts : null;
}

/**
 * The five waterfall stops from the tokens; a missing or unreadable one is the built-in colour.
 *
 * @param {(name: string) => string} token
 */
export function readWaterfallStops(token) {
  return DEFAULT_STOPS.map((fallback, i) => parseColour(token(`--wf-stop-${i}`)) ?? fallback);
}
