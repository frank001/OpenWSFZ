/**
 * The Settings "Colours" tab (FR-145, spec section 11): the DOM over paletteModel.js. The palette
 * being edited is previewed on this page and on the main page behind it while the tab is open.
 *
 * @module paletteEditor
 */

import { getApiKey, redirectToLogin } from './api.js';
import { applyActivePalette, clearPreviewProperties, PALETTE_APPLIED_EVENT, PALETTE_EVENT } from './paletteLoader.js';
import { contrastWarnings, pickerValue } from './paletteEditorLogic.js';
import { copyName, createPaletteModel } from './paletteModel.js';
import { PORTRAIT_QUERY, LANDSCAPE_QUERY } from './phoneLayout.js';

const STOP_PREFIX = '--wf-stop-';
/** Where the five stops sit on the bar: entries 0, 64, 128, 192 and 255 of the table. */
const STOP_PERCENT = [0, 25.1, 50.2, 75.3, 100];
const LIST_ROWS = 9;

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

const api = {
  list: () => request('GET', '/api/v1/palettes'),
  read: (name) => request('GET', paletteUrl(name)),
  put: (name, entries) => request('PUT', paletteUrl(name), { entries }),
  setActive: (name) => request('PUT', '/api/v1/palettes/active', { name }),
  copy: (name, newName) => request('POST', paletteUrl(name, 'copy'), { newName }),
  rename: (name, newName) => request('POST', paletteUrl(name, 'rename'), { newName }),
  remove: (name) => request('DELETE', paletteUrl(name)),
  reset: (name) => request('POST', paletteUrl(name, 'reset')),
};

/** This page and, when it is the Settings window, the page behind it. */
function previewWindows() {
  const windows = [window];
  try {
    if (window.parent !== window && window.parent.document) windows.push(window.parent);
  } catch { /* another origin */ }
  return windows;
}

const byId = (id) => /** @type {any} */ (document.getElementById(id));

/** Asks Save / Discard / Cancel in the page's own dialog; Escape is Cancel. */
function askUnsaved({ canSave }) {
  const dialog = byId('palette-unsaved');
  byId('palette-unsaved-save').disabled = !canSave;
  dialog.returnValue = 'cancel';
  dialog.showModal();
  return new Promise((resolve) => {
    dialog.addEventListener('close', () => resolve(dialog.returnValue || 'cancel'), { once: true });
  });
}

/**
 * @param {{onChange: () => void}} opts called after anything that can change the dirty state
 */
export function createPaletteEditor({ onChange }) {
  const list     = byId('palette-select');
  const group    = byId('palette-group');
  const colours  = byId('palette-rows');
  const stops    = byId('palette-stops');
  const bar      = byId('palette-bar');
  const contrast = byId('palette-contrast');
  const message  = byId('palette-message');
  const buttons  = {
    use: byId('palette-use'), copy: byId('palette-copy'), rename: byId('palette-rename'),
    remove: byId('palette-delete'), reset: byId('palette-reset'), undo: byId('palette-undo'), save: byId('palette-save'),
    theirs: byId('palette-load-theirs'), mine: byId('palette-keep-mine'),
  };
  const conflict = byId('palette-conflict');

  let visible = false;
  /** token → its row's elements, for the rows on screen */
  const rows = new Map();
  /** What the rows were last built for. */
  let built = '';

  const model = createPaletteModel({ api, ask: askUnsaved, onChange: () => render() });
  const { state } = model;

  function say(text) {
    message.textContent = text ?? '';
    message.hidden = !text;
  }

  /** While the tab is open the pages show the palette being edited; otherwise the one in use. */
  function preview() {
    for (const win of previewWindows()) {
      if (visible && state.tokens.length) {
        const style = win.document.documentElement.style;
        // A derived colour nobody changed is left to the style sheet, which derives it from the previewed source.
        for (const { token } of state.tokens) {
          if (state.derived.has(token)) style.removeProperty(token);
          else style.setProperty(token, state.current[token]);
        }
      } else {
        clearPreviewProperties(win);
      }
      win.dispatchEvent(new win.Event(PALETTE_EVENT));
    }
  }

  function box(token, channel, label) {
    const input = document.createElement('input');
    input.type = 'text';
    input.inputMode = channel === 'a' ? 'decimal' : 'numeric';
    input.autocomplete = 'off';
    input.spellcheck = false;
    input.className = 'palette-box';
    input.id = `palette${token}-${channel}`;
    input.setAttribute('aria-label', `${label}: ${channel === 'a' ? 'opacity' : channel.toUpperCase()}`);
    input.addEventListener('input', () => model.setBox(token, channel, input.value));
    return input;
  }

  function row(t) {
    const element = document.createElement('div');
    element.className = 'palette-row';
    const picker = document.createElement('input');
    picker.type = 'color';
    picker.className = 'palette-swatch';
    picker.setAttribute('aria-label', `${t.label}: colour picker`);
    picker.addEventListener('input', () => model.pick(t.token, picker.value));
    const label = document.createElement('span');
    label.className = 'palette-label';
    label.textContent = t.label;
    label.title = t.label;

    const boxes = {};
    for (const channel of Object.keys(state.boxes.get(t.token))) boxes[channel] = box(t.token, channel, t.label);
    const absent = document.createElement('span');
    absent.className = 'palette-box palette-box-absent';
    const reason = document.createElement('span');
    reason.className = 'palette-reason';
    reason.hidden = true;

    element.append(picker, label, ...Object.values(boxes), ...('a' in boxes ? [] : [absent]), reason);
    rows.set(t.token, { picker, boxes, reason });
    return element;
  }

  function buildRows() {
    const inGroups = state.tokens.filter((t) => !t.token.startsWith(STOP_PREFIX));
    const names = [...new Set(inGroups.map((t) => t.group))];
    const chosen = names.includes(group.value) ? group.value : names[0];
    group.replaceChildren(...names.map((name) => {
      const option = document.createElement('option');
      option.value = name;
      option.textContent = `${name} (${inGroups.filter((t) => t.group === name).length})`;
      return option;
    }));
    group.value = chosen;

    rows.clear();
    stops.replaceChildren(...state.tokens.filter((t) => t.token.startsWith(STOP_PREFIX)).map(row));
    colours.replaceChildren(...inGroups.filter((t) => t.group === chosen).map(row));
  }

  function render() {
    // Which rows exist depends on the group and on which colours have an A box.
    const shape = `${group.value}|${[...state.boxes].map(([k, v]) => k + Object.keys(v).length).join()}`;
    if (shape !== built) {
      buildRows();
      built = `${group.value}|${[...state.boxes].map(([k, v]) => k + Object.keys(v).length).join()}`;
    }

    list.replaceChildren(...state.names.map((name) => {
      const option = document.createElement('option');
      option.value = name;
      option.textContent = name
        + (state.info.get(name)?.builtIn ? ' (built-in)' : '')
        + (state.info.get(name)?.changed ? ' (changed)' : '')
        + (name === state.inUse ? ' (in use)' : '')
        + (state.invalidNames.includes(name) ? ' (invalid file)' : '');
      return option;
    }));
    list.value = state.selected;

    for (const [token, parts] of rows) {
      parts.picker.value = pickerValue(state.current[token]);
      let reason = '';
      for (const [channel, input] of Object.entries(parts.boxes)) {
        const text = state.boxes.get(token)[channel];
        if (input.value.trim() !== text) input.value = text;
        const error = state.errors.get(`${token}.${channel}`);
        input.setAttribute('aria-invalid', String(!!error));
        input.title = error ?? '';
        if (error) reason = `${channel.toUpperCase()}: ${error}`;
      }
      parts.reason.textContent = reason;
      parts.reason.hidden = !reason;
    }

    bar.style.background = `linear-gradient(90deg, ${STOP_PERCENT
      .map((p, i) => `${state.current[STOP_PREFIX + i] ?? 'transparent'} ${p}%`).join(', ')})`;

    contrast.replaceChildren(...contrastWarnings(state.current).map((w) => {
      const line = document.createElement('p');
      line.className = 'tx-notice';
      line.textContent = `${w.label}: contrast ${w.ratio.toFixed(1)}, below 4.5. It may be hard to read.`;
      return line;
    }));

    // A12.3: the edited palette was changed on another screen.
    conflict.hidden = !state.conflict;

    // A13.4: a built-in is Default or a shipped palette; it is neither renamed nor deleted, and Reset needs edits.
    buttons.rename.disabled = model.isBuiltIn();
    buttons.remove.disabled = model.isBuiltIn();
    buttons.reset.disabled  = !model.canReset();
    buttons.use.disabled    = state.selected === state.inUse;
    buttons.undo.disabled   = !model.dirty();
    buttons.save.disabled   = !model.canSave();

    preview();
    onChange();
  }

  /** Re-reads the saved style of the pages (after anything that writes), then the preview on top. */
  async function applyInUse() {
    await Promise.all(previewWindows().map((win) => applyActivePalette(win, getApiKey())));
    preview();
  }

  let pending = 0;
  let queue = Promise.resolve();

  /**
   * Runs the tab's actions one at a time: a second click while one is still writing or reading waits
   * for it. The tab is marked busy until the last one is done.
   */
  function act(action) {
    pending++;
    byId('tab-colours').setAttribute('aria-busy', 'true');
    queue = queue.then(() => run(action)).finally(() => {
      if (--pending === 0) byId('tab-colours').removeAttribute('aria-busy');
    });
    return queue;
  }

  /** One action; a failure is shown in words and the files are read again. */
  async function run(action) {
    say('');
    try {
      await action();
    } catch (err) {
      say(err.message);
      try { await model.load(state.selected); } catch (again) { say(again.message); }
    }
    list.value = state.selected;   // a cancelled selection goes back
    await applyInUse();
  }

  list.addEventListener('change', () => act(() => model.select(list.value)));
  group.addEventListener('change', () => { built = ''; render(); });
  buttons.use.addEventListener('click', () => act(() => model.use()));
  buttons.copy.addEventListener('click', () => {
    const name = window.prompt(`Name of the copy of "${state.selected}":`, copyName(state.selected));
    if (name !== null) act(() => model.copy(name));
  });
  buttons.rename.addEventListener('click', () => {
    const name = window.prompt(`New name for "${state.selected}":`, state.selected);
    if (name !== null) act(() => model.rename(name));
  });
  buttons.remove.addEventListener('click', () => {
    if (window.confirm(`Delete the palette "${state.selected}"?`)) act(() => model.remove());
  });
  buttons.reset.addEventListener('click', () => {
    if (window.confirm(`Reset "${state.selected}" to its built-in colours? Your changes to it are lost.`)) act(() => model.reset());
  });
  buttons.undo.addEventListener('click', () => { say(''); act(() => model.undo()); });
  buttons.theirs.addEventListener('click', () => act(() => model.loadTheirs()));
  buttons.mine.addEventListener('click', () => model.keepMine());

  // A12.1/A12.2: new CSS reached this page (the daemon's notice, the re-check, or our own action): read the
  // list and the selected palette again. Edits are never overwritten.
  window.addEventListener(PALETTE_APPLIED_EVENT, () => { if (state.tokens.length) act(() => model.refresh()); });
  buttons.save.addEventListener('click', () => act(() => model.save()));

  // A list box on a wide screen, a plain select box on a phone (A11.7).
  const phone = [PORTRAIT_QUERY, LANDSCAPE_QUERY].map((query) => window.matchMedia(query));
  const shapeList = () => { list.size = phone.some((q) => q.matches) ? 1 : LIST_ROWS; };
  phone.forEach((q) => q.addEventListener('change', shapeList));
  shapeList();

  return {
    load: () => act(() => model.load()),

    /** Called when the Colours tab is shown or left. */
    setVisible(isVisible) {
      visible = isVisible;
      if (state.tokens.length) preview();
    },

    /** "dirty" while there are unsaved colour changes (for the Settings dirty check). */
    snapshot: () => (state.tokens.length && model.dirty() ? 'dirty' : ''),

    dirty: () => state.tokens.length > 0 && model.dirty(),

    /** Asks Save/Discard/Cancel if needed; true when the tab or the window may be left. */
    async leave() {
      say('');
      try {
        const may = await model.guard();
        if (may) await applyInUse();
        return may;
      } catch (err) {
        say(err.message);
        return false;
      }
    },
  };
}
