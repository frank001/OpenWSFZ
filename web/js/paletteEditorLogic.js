/**
 * The rules of the Colours tab (FR-145). No DOM; tested in paletteEditorLogic.test.js.
 *
 * @module paletteEditorLogic
 */

import { parseColour } from './paletteTokens.js';

/** Below this WCAG ratio a pair gets a warning (it never blocks Save). */
export const MIN_CONTRAST = 4.5;

/** The pairs that are checked: [foreground token, background token, words]. */
export const CONTRAST_PAIRS = Object.freeze([
  ['--color-text', '--color-bg', 'Text on background'],
  ['--color-text', '--color-surface', 'Text on surface'],
  ['--color-muted', '--color-bg', 'Muted text on background'],
  ['--color-accent', '--color-bg', 'Accent on background'],
]);

/** The alpha of a colour in one of the four accepted forms (1 when it has none). */
export function alphaOf(text) {
  const hex = /^#[0-9a-f]{6}([0-9a-f]{2})$/i.exec(text ?? '');
  if (hex) return parseInt(hex[1], 16) / 255;
  const rgba = /^rgba\([^,]+,[^,]+,[^,]+,\s*([0-9.]+)\s*\)$/i.exec(text ?? '');
  return rgba ? Number(rgba[1]) : 1;
}

/** `top` painted over the opaque `under`. */
function over(top, alpha, under) {
  return top.map((c, i) => c * alpha + under[i] * (1 - alpha));
}

/** WCAG relative luminance of an [r, g, b]. */
function luminance(rgb) {
  const [r, g, b] = rgb.map((c) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/**
 * The WCAG contrast ratio of `foreground` on `background`, 1 to 21; null when either is unreadable.
 * A translucent foreground is painted over the background first.
 */
export function contrastRatio(foreground, background) {
  const fg = parseColour(foreground);
  const bg = parseColour(background);
  if (!fg || !bg) return null;
  const a = luminance(over(fg, alphaOf(foreground), bg));
  const b = luminance(bg);
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

/** @param {Record<string, string>} values token → colour */
export function contrastWarnings(values) {
  return CONTRAST_PAIRS
    .map(([fg, bg, label]) => ({ label, fg, bg, ratio: contrastRatio(values[fg], values[bg]) }))
    .filter((w) => w.ratio !== null && w.ratio < MIN_CONTRAST);
}

/**
 * A token whose built-in default is derived from another colour (`derived: {from, alpha}` in the token list,
 * and the `color-mix()` default in app.css) has no colour of its own to store: `color-mix()` is not an
 * accepted palette value. This is the colour it comes to, for the R G B A boxes: `alpha` of the `from` colour.
 */
export function derivedColour(token, values) {
  const from = parseColour(values[token.derived.from]);
  const [r, g, b] = from ?? [0, 0, 0];
  const alpha = Math.round(alphaOf(values[token.derived.from]) * token.derived.alpha * 100) / 100;
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

/** Every token's value: the palette's entry, else the built-in default (a derived one follows its source colour). */
export function effectiveValues(tokens, entries) {
  const values = Object.fromEntries(tokens.filter((t) => !t.derived).map((t) => [t.token, entries?.[t.token] ?? t.default]));
  for (const t of tokens.filter((x) => x.derived)) values[t.token] = entries?.[t.token] ?? derivedColour(t, values);
  return Object.fromEntries(tokens.map((t) => [t.token, values[t.token]]));
}

/** The tokens whose value is only derived: built in and not set by the palette. They are never stored. */
export function untouchedDerived(tokens, entries) {
  return new Set(tokens.filter((t) => t.derived && !(t.token in (entries ?? {}))).map((t) => t.token));
}

/** The #rrggbb a colour picker can show for a colour (its alpha is not shown). */
export function pickerValue(text) {
  const rgb = parseColour(text) ?? [0, 0, 0];
  return '#' + rgb.map((c) => c.toString(16).padStart(2, '0')).join('');
}

/**
 * The entries to save: what differs from built-in, and what the palette already set itself. A derived colour
 * the operator has not changed is never saved (`untouched`).
 */
export function entriesToSave(tokens, values, loadedEntries, untouched = null) {
  // Without the editor's own list: a derived colour that is still the computed one is untouched.
  const isUntouched = (t) => untouched
    ? untouched.has(t.token)
    : !!t.derived && values[t.token] === derivedColour(t, values);
  return Object.fromEntries(tokens
    .filter((t) => !isUntouched(t) || t.token in (loadedEntries ?? {}))
    .filter((t) => t.token in (loadedEntries ?? {}) || values[t.token].toLowerCase() !== t.default.toLowerCase())
    .map((t) => [t.token, values[t.token]]));
}
