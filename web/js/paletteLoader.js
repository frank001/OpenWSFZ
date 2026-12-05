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
}

/**
 * Fetches and applies the active palette in `win`.
 *
 * @param {Window} win
 * @param {string|null} key the API key, if any
 * @returns {Promise<boolean>} true when something was applied
 */
export async function applyActivePalette(win, key) {
  if (wantsBuiltIn(win)) return false;

  let css;
  try {
    const response = await win.fetch(PALETTE_CSS_URL, {
      headers: key ? { 'X-Api-Key': key } : {},
      cache: 'no-store',
    });
    if (!response.ok) return false;
    css = await response.text();
  } catch {
    return false;
  }

  injectPaletteCss(win, css);
  return true;
}
