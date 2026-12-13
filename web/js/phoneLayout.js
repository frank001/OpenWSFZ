/**
 * Pure logic of the phone layout and touch input (issue #309, FR-127 to FR-129): the two layout
 * queries, the touch gate, the tap-versus-drag rule, the waterfall sheet's actions, the row sheet's
 * actions and the waterfall's collapse state. No DOM; tested in phoneLayout.test.js.
 *
 * The desktop must not change: the CSS in app.css uses the same two queries, and every JS behaviour
 * here is gated on a touch pointer or on a phone layout.
 *
 * @module phoneLayout
 */

/** Portrait phone: a narrow viewport. */
export const PORTRAIT_QUERY = '(max-width: 600px)';

/**
 * Landscape phone: short, landscape AND a coarse pointer (design D1), so a short, wide DESKTOP window
 * (DevTools docked at the bottom) never flips to the phone layout.
 */
export const LANDSCAPE_QUERY = '(max-height: 500px) and (orientation: landscape) and (pointer: coarse)';

/**
 * Which phone layout is active.
 * @param {(query: string) => {matches: boolean}} matchMedia
 * @returns {'portrait'|'landscape'|null}
 */
export function phoneLayout(matchMedia) {
  try {
    if (matchMedia(PORTRAIT_QUERY).matches) return 'portrait';
    if (matchMedia(LANDSCAPE_QUERY).matches) return 'landscape';
  } catch { /* no matchMedia: the desktop behaviour */ }
  return null;
}

/** A tap moves less than this many CSS px (design D3). */
export const TAP_MAX_MOVE_PX = 10;
/** A tap lasts less than this many ms (design D3). */
export const TAP_MAX_MS = 500;

/**
 * The touch gate (design D2): touch behaviour follows the pointer type, never the screen width.
 * @param {string|undefined} pointerType
 */
export function isTouchPointer(pointerType) {
  return pointerType === 'touch';
}

/**
 * A tap, as opposed to a drag, a long press or a mouse click (design D3).
 * @param {{pointerType: string|undefined, dx: number, dy: number, ms: number}} g
 */
export function isTap(g) {
  return isTouchPointer(g.pointerType)
    && Math.hypot(g.dx, g.dy) < TAP_MAX_MOVE_PX
    && g.ms < TAP_MAX_MS;
}

/**
 * A real touch tap is followed by a compatibility `click` at the same spot. A sheet opened on
 * `pointerup` has its backdrop under that click, which would close it at once. The backdrop therefore
 * ignores clicks for this long after the sheet opened.
 */
export const SHEET_OPEN_GRACE_MS = 400;

/**
 * Whether a backdrop click closes the sheet: not while the tap that opened it is still delivering its click.
 * @param {number} openedAtMs @param {number} nowMs
 */
export function backdropShouldClose(openedAtMs, nowMs) {
  return nowMs - openedAtMs >= SHEET_OPEN_GRACE_MS;
}

/** Highest audio frequency the waterfall shows (the desktop's own scale). */
export const MAX_FREQ_HZ = 3000;

/**
 * The audio frequency under a tap: x within a canvas of the given CSS width, as the desktop's
 * `freqFromEvent` computes it, clamped to the scale.
 * @param {number} x @param {number} cssWidth
 */
export function tapToHz(x, cssWidth) {
  if (!(cssWidth > 0)) return 0;
  return Math.max(0, Math.min(MAX_FREQ_HZ, Math.round((x / cssWidth) * MAX_FREQ_HZ)));
}

/**
 * The buttons of the waterfall sheet and what each sets: the same RX/TX pairs the desktop modifier
 * clicks set, with Hold TX Freq passed through as it is.
 * @param {number} hz @param {number} rxHz @param {number} txHz @param {boolean} holdTxFreq
 * @returns {Array<{id: 'set-rx'|'set-tx'|'set-both', label: string, rxHz: number, txHz: number, holdTxFreq: boolean}>}
 */
export function waterfallSheetActions(hz, rxHz, txHz, holdTxFreq) {
  return [
    { id: 'set-rx',   label: 'Set RX',   rxHz: hz,   txHz,        holdTxFreq },
    { id: 'set-tx',   label: 'Set TX',   rxHz,        txHz: hz,   holdTxFreq },
    { id: 'set-both', label: 'Set both', rxHz: hz,   txHz: hz,    holdTxFreq },
  ];
}

/**
 * The actions of a row's sheet on a touch screen (design D1 and D3). "Answer" is the double-click engage; "Select" is the click on a
 * responder row. A row with none gets no sheet (an empty list).
 *
 * A Fox row (FR-160) is decided first, because a type 0.1 text that names us has no answerer meaning:
 *
 * | Row                          | Hound off      | ticked by hand | click-started                      |
 * |------------------------------|----------------|----------------|------------------------------------|
 * | Fox row, callable            | Call this Fox  | Call this Fox  | Call this Fox                      |
 * | Fox row, unresolved `<...>`  | (none)         | Call this Fox  | (none)                             |
 * | Fox row, first call ours     | (none)         | Call this Fox  | (none)                             |
 * | any other row                | as before      | Call this Fox  | the Hound-off actions (rule M2)    |
 *
 * In a Hound mode ticked by hand any decode may name the Fox (FR-155), so every row offers the engage.
 *
 * @param {{cq: boolean, partner: boolean, responder: boolean, fox?: boolean, foxCallable?: boolean}} rowClass
 * @param {boolean|'off'|'manual'|'clickStarted'} [houndMode]  `true` is the older spelling of 'manual'
 * @returns {Array<{id: 'answer'|'select', label: string}>}
 */
export function rowSheetActions(rowClass, houndMode = 'off') {
  const mode = houndMode === true ? 'manual' : houndMode === false ? 'off' : houndMode;
  const callThisFox = [{ id: /** @type {'answer'} */ ('answer'), label: 'Call this Fox' }];

  if (mode === 'manual') return callThisFox;
  if (rowClass.fox) return rowClass.foxCallable ? callThisFox : [];

  const actions = [];
  if (rowClass.cq || rowClass.partner || rowClass.responder) actions.push({ id: /** @type {'answer'|'select'} */ ('answer'), label: 'Answer' });
  if (rowClass.responder) actions.push({ id: /** @type {'answer'|'select'} */ ('select'), label: 'Select' });
  return actions;
}

/**
 * The element the waterfall toggle is placed before (design D6): in landscape it is a button in the
 * header, left of the links; otherwise a bar of its own above the waterfall.
 * @param {'portrait'|'landscape'|null} layout
 */
export const waterfallToggleAnchor = (layout) => (layout === 'landscape' ? '#status-bar nav' : '#waterfall-panel');

/** localStorage key of the waterfall's collapsed state. */
export const WATERFALL_COLLAPSED_KEY = 'owsfz.waterfall.collapsed';
/** localStorage key of the transcript's collapsed state. */
export const TRANSCRIPT_COLLAPSED_KEY = 'owsfz.transcript.collapsed';

/**
 * Reads a collapse state; works when storage is missing or throws.
 * @param {{getItem: (k: string) => string|null}|null|undefined} storage
 * @param {string} key @param {boolean} fallback
 */
export function readCollapsed(storage, key, fallback) {
  try {
    const v = storage?.getItem(key);
    if (v === '1') return true;
    if (v === '0') return false;
  } catch { /* storage blocked */ }
  return fallback;
}

/**
 * Stores a collapse state; a throwing storage is ignored.
 * @param {{setItem: (k: string, v: string) => void}|null|undefined} storage
 * @param {string} key @param {boolean} collapsed
 */
export function writeCollapsed(storage, key, collapsed) {
  try { storage?.setItem(key, collapsed ? '1' : '0'); } catch { /* storage blocked */ }
}

/**
 * The default collapse state: the waterfall is open in portrait and closed in landscape (the
 * height is too small); the transcript is closed by default.
 * @param {'portrait'|'landscape'|null} layout
 */
export const defaultWaterfallCollapsed = (layout) => layout === 'landscape';
export const defaultTranscriptCollapsed = () => true;
