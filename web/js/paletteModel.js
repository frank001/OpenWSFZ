/**
 * The state and rules of the Colours tab (FR-145, spec section 11): which palette is selected, which
 * is in use, the typed values, and what asks before unsaved changes are lost. No DOM; the API and the
 * Save/Discard/Cancel question are passed in. Tested in paletteModel.test.js.
 *
 * @module paletteModel
 */

import { alphaOf, derivedColour, effectiveValues, entriesToSave, untouchedDerived } from './paletteEditorLogic.js';
import { parseColour } from './paletteTokens.js';

export const DEFAULT_NAME = 'Default';
export const COLOUR_CHANNELS = Object.freeze(['r', 'g', 'b']);
const MAX_NAME_LENGTH = 40;

/** Why a typed box is not accepted, or null when it is. Nothing is ever clamped. */
export function channelError(channel, text) {
  if (channel === 'a') {
    return /^(0|1|0?\.\d{1,2}|1\.0{1,2})$/.test(text) && Number(text) <= 1 ? null : '0 to 1, at most two decimals';
  }
  return /^\d{1,3}$/.test(text) && Number(text) <= 255 ? null : 'a whole number, 0 to 255';
}

/** The boxes' texts for a colour. */
export function toBoxes(colour, withAlpha) {
  const [r, g, b] = parseColour(colour) ?? [0, 0, 0];
  const boxes = { r: String(r), g: String(g), b: String(b) };
  if (withAlpha) boxes.a = String(Math.round(alphaOf(colour) * 100) / 100);
  return boxes;
}

/** How a colour is stored: opaque as #rrggbb, with alpha as rgba(). */
export function composeColour(r, g, b, a = 1) {
  if (Number(a) < 1) return `rgba(${Number(r)}, ${Number(g)}, ${Number(b)}, ${Number(a)})`;
  return '#' + [r, g, b].map((c) => Number(c).toString(16).padStart(2, '0')).join('');
}

/** The same colour, however it is written. */
export function sameColour(a, b) {
  const x = parseColour(a);
  const y = parseColour(b);
  return !!x && !!y && x.every((c, i) => c === y[i]) && Math.abs(alphaOf(a) - alphaOf(b)) < 0.005;
}

/** A palette file's entries as one comparable text (key order does not matter); null for no file. */
export function snapshotOf(entries) {
  return entries ? JSON.stringify(Object.entries(entries).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) : null;
}

/** The name proposed for a copy. */
export function copyName(name) {
  const suffix = ' copy';
  return name.slice(0, MAX_NAME_LENGTH - suffix.length).trimEnd() + suffix;
}

/**
 * @param {{
 *   api: {list: Function, read: Function, put: Function, setActive: Function, copy: Function,
 *         rename: Function, remove: Function, reset: Function},
 *   ask: (question: {canSave: boolean}) => Promise<'save'|'discard'|'cancel'>,
 *   onChange?: () => void,
 * }} deps
 */
export function createPaletteModel({ api, ask, onChange = () => {} }) {
  const state = {
    tokens: [],
    names: [DEFAULT_NAME],
    /** name → {builtIn, changed} (A13.4); a built-in has edits stored when `changed`. */
    info: new Map([[DEFAULT_NAME, { builtIn: true, changed: false }]]),
    invalidNames: [],
    inUse: DEFAULT_NAME,
    selected: DEFAULT_NAME,
    loadedEntries: {},
    saved: {},
    current: {},
    /** token → typed texts */
    boxes: new Map(),
    /** "token.channel" → reason */
    errors: new Map(),
    /** Derived colours (the idle TX text) the operator has not changed: shown computed, never saved or previewed. */
    derived: new Set(),
    /** What the selected palette's file held when this tab last read or wrote it (snapshotOf). */
    baseline: null,
    /** The file as it is now, while `conflict` is set. */
    arrived: null,
    /** null, or 'changed' / 'gone': the selected palette was changed elsewhere while it has unsaved edits (A12.3). */
    conflict: null,
  };

  /** Reads the list answer: names, and which are built in and changed (an older daemon: only Default is built in). */
  function takeList(list) {
    state.names = list.names;
    state.info = new Map(list.names.map((name) => [name, { builtIn: name === DEFAULT_NAME, changed: false }]));
    for (const p of list.palettes ?? []) state.info.set(p.name, { builtIn: !!p.builtIn, changed: !!p.changed });
    state.invalidNames = list.invalid;
    state.inUse = list.active;
  }

  /** An A box only where the colour has alpha. */
  const hasAlpha = (token) => {
    const t = state.tokens.find((x) => x.token === token);
    return !!t.derived || alphaOf(t.default) < 1 || alphaOf(state.saved[token]) < 1;
  };

  function showValues(values) {
    state.derived = untouchedDerived(state.tokens, state.loadedEntries);
    state.current = { ...values };
    state.errors.clear();
    state.boxes = new Map(state.tokens.map((t) => [t.token, toBoxes(values[t.token], hasAlpha(t.token))]));
  }

  /** Reads the list and `name` (the one in use when not given or gone), dropping any edits. */
  async function load(name) {
    const list = await api.list();
    state.tokens = list.tokens;
    takeList(list);
    state.selected = list.names.find((n) => n.toLowerCase() === name?.trim().toLowerCase()) ?? list.active;
    state.loadedEntries = (await api.read(state.selected)).entries;
    state.baseline = snapshotOf(state.loadedEntries);
    state.conflict = null;
    state.saved = effectiveValues(state.tokens, state.loadedEntries);
    showValues(state.saved);
    onChange();
  }

  // A derived colour nobody changed follows its source and is never "changed" itself.
  const changed = () => state.tokens.map((t) => t.token)
    .filter((k) => !state.derived.has(k) && !sameColour(state.current[k], state.saved[k]));
  const dirty = () => state.errors.size > 0 || changed().length > 0;
  const canSave = () => state.errors.size === 0 && changed().length > 0;

  /** Takes the boxes of one token over into its colour, if they are all valid. */
  function apply(token) {
    const boxes = state.boxes.get(token);
    let valid = true;
    for (const [channel, text] of Object.entries(boxes)) {
      const error = channelError(channel, text);
      if (error) { state.errors.set(`${token}.${channel}`, error); valid = false; }
      else state.errors.delete(`${token}.${channel}`);
    }
    if (valid) {
      const colour = composeColour(boxes.r, boxes.g, boxes.b, boxes.a ?? 1);
      // Typed back to what was saved: keep the saved writing, so nothing looks changed.
      state.current[token] = sameColour(colour, state.saved[token]) ? state.saved[token] : colour;
      followDerived(token);
    }
    onChange();
  }

  /**
   * A changed colour: a derived token it is the source of follows it while untouched; a derived token itself
   * counts as the operator's once it is not the computed colour any more.
   */
  function followDerived(token) {
    const own = state.tokens.find((t) => t.token === token);
    if (own?.derived) {
      if (sameColour(state.current[token], derivedColour(own, state.current))) state.derived.add(token);
      else state.derived.delete(token);
    }
    for (const t of state.tokens.filter((x) => x.derived && x.derived.from === token && state.derived.has(x.token))) {
      state.current[t.token] = derivedColour(t, state.current);
      state.boxes.set(t.token, toBoxes(state.current[t.token], true));
    }
  }

  function setBox(token, channel, text) {
    state.boxes.get(token)[channel] = text.trim();
    apply(token);
  }

  /** The colour picker chose `hex`; the alpha box stays. */
  function pick(token, hex) {
    const [r, g, b] = parseColour(hex);
    Object.assign(state.boxes.get(token), { r: String(r), g: String(g), b: String(b) });
    apply(token);
  }

  /**
   * A change arrived from elsewhere (the palette in use, or a file): the list is read again, and so is the
   * selected palette. Edits are never overwritten; with edits, a change to the selected palette itself is
   * reported as a conflict (A12.3). Without edits the tab simply shows the new state.
   */
  async function refresh() {
    const list = await api.list();
    takeList(list);

    const found = list.names.find((n) => n.toLowerCase() === state.selected.toLowerCase());
    let snap = null;
    if (found) {
      state.selected = found;
      try { snap = snapshotOf((await api.read(found)).entries); } catch { snap = null; }
    }
    if (snap === state.baseline) { onChange(); return; }

    if (!dirty()) { await load(snap === null ? undefined : state.selected); return; }
    state.conflict = snap === null ? 'gone' : 'changed';
    state.arrived = snap;
    onChange();
  }

  /** "Keep mine": the edits stay, and the next Save overwrites (or creates the palette again). */
  function keepMine() {
    state.baseline = state.arrived;
    state.conflict = null;
    onChange();
  }

  /** "Load theirs": the edits are dropped for the palette as it is now (the one in use when it is gone). */
  async function loadTheirs() {
    const gone = state.conflict === 'gone';
    await load(gone ? undefined : state.selected);
  }

  /** Back to the last saved state; when the file changed elsewhere meanwhile, to the file as it is now. */
  async function undo() {
    if (state.conflict) { await loadTheirs(); return; }
    showValues(state.saved);
    onChange();
  }

  /** Writes the selected palette; it does not change which palette is in use. */
  async function save() {
    if (!canSave()) return false;
    await api.put(state.selected, entriesToSave(state.tokens, state.current, state.loadedEntries, state.derived));
    await load(state.selected);
    return true;
  }

  /** True when it is fine to go on: nothing unsaved, or the operator saved or discarded it. */
  async function guard() {
    if (!dirty()) return true;
    const answer = await ask({ canSave: canSave() });
    if (answer === 'save') return save();
    if (answer === 'discard') { await undo(); return true; }
    return false;
  }

  /** Runs one action after the guard; false when the operator cancelled. */
  async function guarded(action) {
    if (!(await guard())) return false;
    await action();
    return true;
  }

  return {
    state,
    load,
    dirty,
    canSave,
    guard,
    setBox,
    pick,
    undo,
    save,
    refresh,
    keepMine,
    loadTheirs,
    /** Selecting is for editing only: the palette in use does not change. */
    select: (name) => (name === state.selected ? Promise.resolve(true) : guarded(() => load(name))),
    use: () => guarded(async () => { await api.setActive(state.selected); await load(state.selected); }),
    /** The copy is selected, not used. */
    copy: (newName) => guarded(async () => { await api.copy(state.selected, newName); await load(newName); }),
    rename: (newName) => guarded(async () => { await api.rename(state.selected, newName); await load(newName); }),
    remove: () => guarded(async () => { await api.remove(state.selected); await load(); }),
    /** Reset to built-in: drops the stored edits of the selected built-in (A13.3). */
    reset: () => guarded(async () => { await api.reset(state.selected); await load(state.selected); }),
    isBuiltIn: () => !!state.info.get(state.selected)?.builtIn,
    /** Reset is for a built-in that has edits stored (A13.4). */
    canReset: () => !!state.info.get(state.selected)?.builtIn && !!state.info.get(state.selected)?.changed,
  };
}
