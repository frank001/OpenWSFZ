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

/** True for #rgb, #rrggbb, #rrggbbaa and rgba(r, g, b, a): what the daemon accepts. */
export function isColour(text) {
  if (!parseColour(text)) return false;
  if (!/^rgb/i.test(text)) return true;
  const alpha = alphaOf(text);
  return /^rgba\(/i.test(text) && alpha >= 0 && alpha <= 1;
}

/** Every token's value: the palette's entry, else the built-in default. */
export function effectiveValues(tokens, entries) {
  return Object.fromEntries(tokens.map((t) => [t.token, entries?.[t.token] ?? t.default]));
}

/** The #rrggbb a colour picker can show for a colour (its alpha is not shown). */
export function pickerValue(text) {
  const rgb = parseColour(text) ?? [0, 0, 0];
  return '#' + rgb.map((c) => c.toString(16).padStart(2, '0')).join('');
}

/** The colour after the picker chose `hex`: a translucent colour keeps its alpha. */
export function withPickedColour(current, hex) {
  const alpha = alphaOf(current);
  if (alpha >= 1) return hex;
  const [r, g, b] = parseColour(hex);
  return `rgba(${r}, ${g}, ${b}, ${Math.round(alpha * 100) / 100})`;
}

/** The entries to save: what differs from built-in, and what the palette already set itself. */
export function entriesToSave(tokens, values, loadedEntries) {
  return Object.fromEntries(tokens
    .filter((t) => t.token in (loadedEntries ?? {}) || values[t.token].toLowerCase() !== t.default.toLowerCase())
    .map((t) => [t.token, values[t.token]]));
}
