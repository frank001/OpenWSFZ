/**
 * The Settings "Colours" tab (FR-145): choose, copy, rename, delete and reset palettes, and edit one
 * with a live preview on this page and on the main page behind the Settings window. The rules are in
 * paletteEditorLogic.js.
 *
 * @module paletteEditor
 */

import { getApiKey, redirectToLogin } from './api.js';
import { applyActivePalette, PALETTE_EVENT } from './paletteLoader.js';
import {
  contrastWarnings, effectiveValues, entriesToSave, isColour, pickerValue, withPickedColour,
} from './paletteEditorLogic.js';

const DEFAULT_NAME = 'Default';

async function request(method, url, body) {
  const key = getApiKey();
  const response = await fetch(url, {
    method,
    headers: {
      ...(key ? { 'X-Api-Key': key } : {}),
      ...(body ? { 'Content-Type': 'application/json' } : {}),
    },
    body: body ? JSON.stringify(body) : undefined,
    cache: 'no-store',
  });
  if (response.status === 401) { redirectToLogin(); return new Promise(() => {}); }
  if (!response.ok) {
    let detail = '';
    try {
      const text = await response.text();
      detail = JSON.parse(text)?.detail ?? JSON.parse(text);
    } catch { /* keep the status */ }
    throw new Error(typeof detail === 'string' && detail ? detail : `HTTP ${response.status}`);
  }
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}

const paletteUrl = (name, action) => `/api/v1/palettes/${encodeURIComponent(name)}${action ? '/' + action : ''}`;

/** This page and, when it is the Settings window, the page behind it. */
function previewWindows() {
  const windows = [window];
  try {
    if (window.parent !== window && window.parent.document) windows.push(window.parent);
  } catch { /* another origin */ }
  return windows;
}

/**
 * @param {{onChange: () => void}} opts called after anything that can change the dirty state
 */
export function createPaletteEditor({ onChange }) {
  const select   = /** @type {HTMLSelectElement} */ (document.getElementById('palette-select'));
  const rows     = document.getElementById('palette-rows');
  const contrast = document.getElementById('palette-contrast');
  const message  = document.getElementById('palette-message');
  const buttons  = {
    copy:   /** @type {HTMLButtonElement} */ (document.getElementById('palette-copy')),
    rename: /** @type {HTMLButtonElement} */ (document.getElementById('palette-rename')),
    remove: /** @type {HTMLButtonElement} */ (document.getElementById('palette-delete')),
    reset:  /** @type {HTMLButtonElement} */ (document.getElementById('palette-reset')),
  };

  let tokens = [];
  let name = DEFAULT_NAME;
  let loadedEntries = {};
  let saved = {};
  let current = {};
  /** token → its two inputs */
  const inputs = new Map();

  const changedTokens = () => tokens.map((t) => t.token).filter((t) => current[t] !== saved[t]);

  function say(text) {
    message.textContent = text ?? '';
    message.hidden = !text;
  }

  /** Inline properties on the previewed pages for exactly the unsaved changes. */
  function preview() {
    const changed = new Set(changedTokens().filter((t) => isColour(current[t])));
    for (const win of previewWindows()) {
      const style = win.document.documentElement.style;
      for (const { token } of tokens) {
        if (changed.has(token)) style.setProperty(token, current[token]);
        else style.removeProperty(token);
      }
      win.dispatchEvent(new win.Event(PALETTE_EVENT));
    }
  }

  function clearPreview() {
    for (const win of previewWindows()) {
      const style = win.document.documentElement.style;
      for (const { token } of tokens) style.removeProperty(token);
      win.dispatchEvent(new win.Event(PALETTE_EVENT));
    }
  }

  function showContrast() {
    contrast.replaceChildren(...contrastWarnings(current).map((w) => {
      const line = document.createElement('p');
      line.className = 'tx-notice';
      line.textContent = `${w.label}: contrast ${w.ratio.toFixed(1)}, below 4.5. It may be hard to read.`;
      return line;
    }));
  }

  function edit(token, value) {
    current[token] = value;
    const pair = inputs.get(token);
    if (pair.text.value !== value) pair.text.value = value;
    if (isColour(value)) pair.picker.value = pickerValue(value);
    pair.text.setAttribute('aria-invalid', String(!isColour(value)));
    preview();
    showContrast();
    onChange();
  }

  function buildRows() {
    inputs.clear();
    const groups = new Map();
    for (const t of tokens) {
      if (!groups.has(t.group)) groups.set(t.group, []);
      groups.get(t.group).push(t);
    }

    rows.replaceChildren(...[...groups].map(([group, members]) => {
      const set = document.createElement('fieldset');
      set.className = 'palette-group';
      const legend = document.createElement('legend');
      legend.textContent = group;
      set.appendChild(legend);

      for (const t of members) {
        const row = document.createElement('div');
        row.className = 'palette-row';
        const label = document.createElement('label');
        label.textContent = t.label;
        label.htmlFor = 'palette' + t.token;
        const picker = document.createElement('input');
        picker.type = 'color';
        picker.setAttribute('aria-label', `${t.label}: colour picker`);
        const text = document.createElement('input');
        text.type = 'text';
        text.id = 'palette' + t.token;
        text.spellcheck = false;
        text.autocomplete = 'off';
        picker.addEventListener('input', () => edit(t.token, withPickedColour(current[t.token], picker.value)));
        text.addEventListener('input', () => edit(t.token, text.value.trim()));
        inputs.set(t.token, { picker, text });
        row.append(label, picker, text);
        set.appendChild(row);
      }
      return set;
    }));
  }

  function showValues() {
    for (const { token } of tokens) {
      const pair = inputs.get(token);
      pair.text.value = current[token];
      pair.picker.value = pickerValue(current[token]);
      pair.text.setAttribute('aria-invalid', 'false');
    }
    showContrast();
  }

  /** Reads the list and the active palette, and applies it to the previewed pages. */
  async function load() {
    const list = await request('GET', '/api/v1/palettes');
    tokens = list.tokens;
    name = list.active;

    select.replaceChildren(...list.names.map((n) => {
      const option = document.createElement('option');
      option.value = n;
      option.textContent = list.invalid.includes(n) ? `${n} (invalid file: not applied)` : n;
      return option;
    }));
    select.value = name;

    loadedEntries = (await request('GET', paletteUrl(name))).entries;
    saved = effectiveValues(tokens, loadedEntries);
    current = { ...saved };
    if (inputs.size !== tokens.length) buildRows();
    showValues();

    buttons.rename.hidden = name === DEFAULT_NAME;
    buttons.remove.hidden = name === DEFAULT_NAME;
    buttons.reset.hidden  = name !== DEFAULT_NAME;

    await Promise.all(previewWindows().map((win) => applyActivePalette(win, getApiKey())));
    clearPreview();
    onChange();
  }

  /** Runs one action on the palette files; unsaved edits are dropped by the reload. */
  async function act(action) {
    say('');
    try {
      await action();
    } catch (err) {
      say(err.message);
    }
    try {
      await load();
    } catch (err) {
      say(err.message);
    }
  }

  select.addEventListener('change', () => act(() => request('PUT', '/api/v1/palettes/active', { name: select.value })));

  buttons.copy.addEventListener('click', () => {
    const newName = window.prompt(`Name of the copy of "${name}":`);
    if (newName === null) return;
    act(async () => {
      await request('POST', paletteUrl(name, 'copy'), { newName });
      await request('PUT', '/api/v1/palettes/active', { name: newName.trim() });
    });
  });

  buttons.rename.addEventListener('click', () => {
    const newName = window.prompt(`New name for "${name}":`, name);
    if (newName !== null) act(() => request('POST', paletteUrl(name, 'rename'), { newName }));
  });

  buttons.remove.addEventListener('click', () => {
    if (window.confirm(`Delete the palette "${name}"?`)) act(() => request('DELETE', paletteUrl(name)));
  });

  buttons.reset.addEventListener('click', () => {
    if (window.confirm('Reset the Default palette to the built-in colours?'))
      act(() => request('POST', '/api/v1/palettes/Default/reset'));
  });

  return {
    load: () => act(async () => {}),

    /** The unsaved changes as text; "{}" when there are none (for the Settings dirty check). */
    snapshot: () => JSON.stringify(Object.fromEntries(changedTokens().map((t) => [t, current[t]]))),

    /** The label of the first value that is not an accepted colour, or null. */
    invalidValue: () => tokens.find((t) => !isColour(current[t.token]))?.label ?? null,

    /** Writes the palette when it was edited. */
    async save() {
      if (changedTokens().length === 0) return;
      await request('PUT', paletteUrl(name), { entries: entriesToSave(tokens, current, loadedEntries) });
      await load();
    },

    /** Drops the unsaved changes and their preview. */
    revert() {
      current = { ...saved };
      if (inputs.size) showValues();
      clearPreview();
    },
  };
}
