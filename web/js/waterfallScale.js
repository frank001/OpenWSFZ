/**
 * Waterfall time-scale control helpers (FR-110): the browser-storage guard and
 * the hover text. DOM-free: the storage is passed in as a getter, so Node can
 * test it, including a storage that throws.
 *
 * @module waterfallScale
 */

import { normaliseLinesPerRow, DEFAULT_LINES_PER_ROW, LINE_PERIOD_S } from './waterfallHistory.js';

/** `localStorage` key holding the chosen lines-per-row (a per-viewer display preference). */
export const STORAGE_KEY = 'owsfz.waterfall.linesPerRow';

const SECONDS_PER_MINUTE = 60;

/**
 * The stored scale, or 1 when it is missing, invalid or the storage is
 * unavailable. Never throws.
 * @param {() => Storage} getStorage  Returns the storage (may throw, as `window.localStorage` can).
 * @returns {number}
 */
export function readStoredLinesPerRow(getStorage) {
  try {
    return normaliseLinesPerRow(getStorage().getItem(STORAGE_KEY));
  } catch {
    return DEFAULT_LINES_PER_ROW;
  }
}

/**
 * Stores the chosen scale. Never throws; returns whether it was written.
 * @param {() => Storage} getStorage
 * @param {number} k
 * @returns {boolean}
 */
export function writeStoredLinesPerRow(getStorage, k) {
  try {
    getStorage().setItem(STORAGE_KEY, String(normaliseLinesPerRow(k)));
    return true;
  } catch {
    return false;
  }
}

/**
 * How much history `rows` pixel rows show at `k` lines per row:
 * rows x k x 0.1707 s, as "N min M s" (or "M s" under a minute).
 * @param {number} rows
 * @param {number} k
 * @returns {string}
 */
export function historySpanText(rows, k) {
  const total   = Math.round(Math.max(0, rows) * k * LINE_PERIOD_S);
  const minutes = Math.floor(total / SECONDS_PER_MINUTE);
  const seconds = total % SECONDS_PER_MINUTE;
  return minutes > 0 ? `${minutes} min ${seconds} s` : `${seconds} s`;
}
