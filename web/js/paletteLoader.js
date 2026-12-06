/**
 * Applies the active colour palette to a page (FR-145, spec K2). The CSS is fetched with the API key
 * and injected, so the passphrase never goes into a URL. A failed or unauthorised fetch applies
 * nothing and never redirects. With <c>?palette=default</c> in the page's address, or in the
 * same-origin parent's, nothing is applied: the way back from a palette that cannot be read.
 * Dependencies are passed in; tested in paletteLoader.test.js.
 *
 * @module paletteLoader
 */

export const PALETTE_CSS_URL = '/api/v1/palette/active.css';
export const STYLE_ID = 'active-palette';
/** Dispatched on a window after its palette changed, so canvas drawing reads the colours again. */
export const PALETTE_EVENT = 'palette-changed';
/**
 * Dispatched on a window only when new palette CSS was injected into it (not by an unsaved preview), so
 * the Colours tab can tell that the palette in use, or a file, changed elsewhere (A12.3).
 */
export const PALETTE_APPLIED_EVENT = 'palette-css-applied';
/** How often a page asks whether the palette changed (A12.2); a 304 is a few hundred bytes. */
export const PALETTE_RECHECK_MS = 10_000;

/** The ETag of the CSS last injected into each window. */
const lastEtag = new WeakMap();

/** The page's own address, or the parent's (the Settings window is a frame), asks for the built-in colours. */
export function wantsBuiltIn(win) {
  const asks = (search) => new URLSearchParams(search).get('palette') === 'default';
  if (asks(win.location.search)) return true;
  try {
    return win.parent !== win && asks(win.parent.location.search);
  } catch {
    return false;   // another origin: not ours to read
  }
}

/** Removes an unsaved preview: the colour tokens set inline on the page's root, and nothing else. */
export function clearPreviewProperties(win) {
  const style = win.document.documentElement.style;
  for (const name of Array.from(style)) {
    if (name.startsWith('--color-') || name.startsWith('--wf-')) style.removeProperty(name);
  }
}

/** Puts `css` in the page's palette style element (creating it after the style sheets). */
export function injectPaletteCss(win, css) {
  const doc = win.document;
  let style = doc.getElementById(STYLE_ID);
  if (!style) {
    style = doc.createElement('style');
    style.id = STYLE_ID;
    doc.head.appendChild(style);
  }
  style.textContent = css;
  win.dispatchEvent(new win.Event(PALETTE_EVENT));
  win.dispatchEvent(new win.Event(PALETTE_APPLIED_EVENT));
}

/**
 * Fetches and applies the active palette in `win`. When the CSS is what the window already has (the
 * daemon answers 304 to the ETag), nothing is touched. A `?palette=default` window asks for nothing.
 *
 * @param {Window} win
 * @param {string|null} key the API key, if any
 * @returns {Promise<boolean>} true when new CSS was applied
 */
export async function applyActivePalette(win, key) {
  if (wantsBuiltIn(win)) return false;

  let css;
  try {
    const known = lastEtag.get(win);
    const response = await win.fetch(PALETTE_CSS_URL, {
      headers: { ...(key ? { 'X-Api-Key': key } : {}), ...(known ? { 'If-None-Match': known } : {}) },
      cache: 'no-store',
    });
    if (response.status === 304 || !response.ok) return false;
    css = await response.text();
    const etag = response.headers?.get?.('ETag');
    if (etag) lastEtag.set(win, etag); else lastEtag.delete(win);
  } catch {
    return false;
  }

  injectPaletteCss(win, css);
  return true;
}

/** The palette changed (the daemon said so): every window in `windows` reads it again (A12.1). */
export function applyEverywhere(windows, key) {
  return Promise.all(windows.map((win) => applyActivePalette(win, key)));
}

/**
 * A12.2: asks again every `intervalMs`, and whenever the page becomes visible or gains focus, so pages
 * without a WebSocket and hand-edited files are followed without a file watcher. Returns a stop function.
 * Timers and the page are passed in so the test can drive them.
 *
 * @param {Window} win
 * @param {() => string|null} getKey
 * @param {{setInterval?: Function, clearInterval?: Function, intervalMs?: number}} [timers]
 */
export function watchPalette(win, getKey, { setInterval: every = win.setInterval.bind(win),
  clearInterval: stopEvery = win.clearInterval.bind(win), intervalMs = PALETTE_RECHECK_MS } = {}) {
  const check = () => { applyActivePalette(win, getKey()); };
  const onVisible = () => { if (win.document.visibilityState === 'visible') check(); };
  const timer = every(check, intervalMs);
  win.document.addEventListener('visibilitychange', onVisible);
  win.addEventListener('focus', check);
  return () => {
    stopEvery(timer);
    win.document.removeEventListener('visibilitychange', onVisible);
    win.removeEventListener('focus', check);
  };
}
