/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { channelError, composeColour, copyName, createPaletteModel, sameColour, toBoxes } from './paletteModel.js';

const tokens = JSON.parse(readFileSync(new URL('../palette-tokens.json', import.meta.url), 'utf8')).tokens;

/** A daemon's palettes in memory, with a record of what was written. */
function fakeApi() {
  const files = new Map([['Default', {}], ['Night', { '--color-bg': '#000000' }]]);
  const store = { active: 'Default', calls: [], builtIns: new Set(['Default']), changed: new Set() };
  const write = (call) => store.calls.push(call);
  return {
    store,
    files,
    api: {
      list: async () => ({
        names: [...files.keys()],
        palettes: [...files.keys()].map((name) => ({ name, builtIn: store.builtIns.has(name), changed: store.changed.has(name) })),
        invalid: [], active: store.active, tokens,
      }),
      read: async (name) => ({ name, entries: { ...files.get(name) } }),
      put: async (name, entries) => { write(`put ${name}`); files.set(name, entries); },
      setActive: async (name) => { write(`use ${name}`); store.active = name; },
      copy: async (name, newName) => { write(`copy ${name}`); files.set(newName.trim(), { ...files.get(name) }); },
      rename: async (name, newName) => {
        write(`rename ${name}`);
        files.set(newName, files.get(name)); files.delete(name);
        if (store.active === name) store.active = newName;
      },
      remove: async (name) => { write(`remove ${name}`); files.delete(name); if (store.active === name) store.active = 'Default'; },
      reset: async (name) => { write(`reset ${name}`); if (store.builtIns.has(name)) files.set(name, {}); store.changed.delete(name); },
    },
  };
}

async function make(answer = 'cancel') {
  const fake = fakeApi();
  const asked = [];
  const answers = { next: answer };
  const model = createPaletteModel({ api: fake.api, ask: async (q) => { asked.push(q); return answers.next; } });
  await model.load();
  return { ...fake, model, asked, answers };
}

test('FR-145: T17: selecting does not change which palette is in use; Use does; Save does not', async () => {
  const { model, store } = await make();

  await model.select('Night');
  assert.equal(model.state.selected, 'Night');
  assert.equal(model.state.inUse, 'Default');
  assert.deepEqual(store.calls, []);

  model.setBox('--color-bg', 'r', '9');
  assert.equal(await model.save(), true);
  assert.deepEqual(store.calls, ['put Night']);
  assert.equal(store.active, 'Default', 'Save does not use');

  await model.use();
  assert.equal(store.active, 'Night');
  assert.equal(model.state.inUse, 'Night');
});

test('FR-145: T18: Copy selects the copy and leaves the one in use unchanged', async () => {
  const { model, store, files } = await make();
  assert.equal(copyName('Night'), 'Night copy');
  assert.ok(copyName('x'.repeat(40)).length <= 40);

  await model.select('Night');
  await model.copy('Night copy');

  assert.equal(model.state.selected, 'Night copy');
  assert.equal(store.active, 'Default');
  assert.ok(files.has('Night copy'));
});

const ACTIONS = {
  'select another': (m) => m.select('Default'),
  use: (m) => m.use(),
  copy: (m) => m.copy('Other'),
  rename: (m) => m.rename('Renamed'),
  delete: (m) => m.remove(),
  reset: (m) => m.reset(),
  'leave the tab or close': (m) => m.guard(),
};

for (const [name, action] of Object.entries(ACTIONS)) {
  test(`FR-145: T19: with unsaved edits "${name}" asks; Cancel keeps everything, Discard drops, Save writes`, async () => {
    for (const answer of ['cancel', 'discard', 'save']) {
      const { model, store, files, asked } = await make(answer);
      await model.select('Night');
      model.setBox('--color-bg', 'r', '9');

      const went = await action(model);

      assert.equal(asked.length, 1, `${name}: asked`);
      assert.deepEqual(asked[0], { canSave: true });
      if (answer === 'cancel') {
        assert.equal(went, false);
        assert.deepEqual(store.calls, []);
        assert.equal(model.state.selected, 'Night');
        assert.equal(model.state.boxes.get('--color-bg').r, '9', 'the typed value is still there');
        assert.ok(model.dirty());
      } else {
        assert.equal(went, true);
        assert.equal(store.calls.includes('put Night'), answer === 'save', `${name}/${answer}`);
        assert.ok(!model.dirty());
        if (answer === 'discard' && files.has('Night')) assert.equal(files.get('Night')['--color-bg'], '#000000');
      }
    }
  });
}

test('FR-145: T19: without edits nothing asks; Undo returns to the last saved state', async () => {
  const { model, asked } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  model.undo();
  assert.equal(model.state.boxes.get('--color-bg').r, '0');
  assert.equal(await model.guard(), true);
  await model.select('Default');
  assert.equal(asked.length, 0);
});

test('FR-145: T19: a group change is a matter of the view only: the model keeps every edit', async () => {
  const { model } = await make();
  model.setBox('--color-bg', 'r', '9');          // a Base colour
  model.setBox('--color-armed', 'g', '999');     // a Transmit colour, invalid
  assert.equal(model.state.boxes.get('--color-bg').r, '9');
  assert.equal(model.state.boxes.get('--color-armed').g, '999');
  assert.ok(model.dirty());
});

test('FR-145: T20: an out-of-range or unreadable value is invalid, not applied, and Save is disabled', async () => {
  for (const [token, channel, text] of [
    ['--color-bg', 'r', '256'], ['--color-bg', 'r', '-1'], ['--color-bg', 'r', '1.5'], ['--color-bg', 'r', ''],
    ['--color-bg', 'r', 'abc'], ['--color-popup-shadow', 'a', '1.01'], ['--color-popup-shadow', 'a', '0.123'],
  ]) {
    const { model, store, asked, answers } = await make();
    const before = model.state.current[token];

    model.setBox('--color-text', 'r', '1');       // a valid edit elsewhere does not make Save possible
    model.setBox(token, channel, text);

    assert.ok(model.state.errors.get(`${token}.${channel}`), `${channel} ${text}`);
    assert.equal(model.state.current[token], before, 'not applied, not clamped');
    assert.equal(model.state.boxes.get(token)[channel], text, 'the box keeps what was typed');
    assert.equal(model.canSave(), false);
    assert.equal(await model.save(), false);
    assert.deepEqual(store.calls, []);
    answers.next = 'cancel';
    await model.guard();
    assert.deepEqual(asked.at(-1), { canSave: false }, 'the question offers no Save');
  }
});

test('FR-145: T20: valid values are applied, also at the edges, and the picker writes the boxes', async () => {
  const { model } = await make();
  model.setBox('--color-bg', 'r', '255');
  model.setBox('--color-bg', 'g', '0');
  assert.equal(model.state.current['--color-bg'], '#ff0017');
  assert.equal(model.canSave(), true);

  model.setBox('--color-popup-shadow', 'a', '.5');
  assert.equal(model.state.current['--color-popup-shadow'], 'rgba(0, 0, 0, 0.5)');

  model.pick('--color-popup-shadow', '#102030');
  assert.deepEqual(model.state.boxes.get('--color-popup-shadow'), { r: '16', g: '32', b: '48', a: '.5' });
  assert.equal(model.state.current['--color-popup-shadow'], 'rgba(16, 32, 48, 0.5)');

  assert.equal(channelError('a', '1'), null);
  assert.equal(channelError('b', '007'), null);
});

test('FR-145: T21: an opaque colour is stored as #rrggbb, one with alpha as rgba()', async () => {
  assert.equal(composeColour('13', '17', '23'), '#0d1117');
  assert.equal(composeColour(0, 0, 0, '0.45'), 'rgba(0, 0, 0, 0.45)');
  assert.equal(composeColour(0, 0, 0, '1'), '#000000');

  const { model, files } = await make();
  model.setBox('--color-btn-primary-text', 'r', '14');
  model.setBox('--color-popup-shadow', 'a', '0.2');
  await model.save();
  assert.equal(files.get('Default')['--color-btn-primary-text'], '#0e1117');
  assert.equal(files.get('Default')['--color-popup-shadow'], 'rgba(0, 0, 0, 0.2)');
});

test('FR-145: A box only where the colour has alpha; typing a value back leaves nothing to save', async () => {
  const { model } = await make();
  assert.deepEqual(Object.keys(model.state.boxes.get('--color-bg')), ['r', 'g', 'b']);
  assert.deepEqual(Object.keys(model.state.boxes.get('--color-popup-shadow')), ['r', 'g', 'b', 'a']);
  assert.deepEqual(toBoxes('#11223380', true), { r: '17', g: '34', b: '51', a: '0.5' });
  assert.ok(sameColour('#fff', '#ffffff'));

  // --color-armed-text is written "#fff" built in.
  model.setBox('--color-armed-text', 'r', '1');
  model.setBox('--color-armed-text', 'r', '255');
  assert.equal(model.state.current['--color-armed-text'], '#fff');
  assert.equal(model.dirty(), false);
});

test('FR-145: the tab as drawn: list, five buttons, waterfall bar, Show group, footer; one-row tab bar', () => {
  const html = readFileSync(new URL('../settings.html', import.meta.url), 'utf8');
  for (const id of ['palette-select', 'palette-use', 'palette-copy', 'palette-rename', 'palette-delete', 'palette-reset',
    'palette-bar', 'palette-stops', 'palette-group', 'palette-rows', 'palette-contrast', 'palette-undo', 'palette-save',
    'palette-unsaved']) assert.match(html, new RegExp(`id="${id}"`), id);
  assert.match(html, />\s*External\s*<\/button>/);
  const css = readFileSync(new URL('../css/app.css', import.meta.url), 'utf8');
  assert.match(css, /\.settings-tabs \{\s*display: flex;\s*flex-wrap: nowrap;[^}]*overflow-x: auto;/);
});

// ── T25: a change arrives from another screen (A12.3) ────────────────────────────────────────────────

test('FR-144: T25: without edits an arriving change is simply shown; the list is refreshed', async () => {
  const { model, files, store } = await make();
  await model.select('Night');

  files.set('Night', { '--color-bg': '#112233' });      // another screen saved it
  files.set('Dusk', {}); store.active = 'Dusk';          // and used another one
  await model.refresh();

  assert.deepEqual(model.state.names, ['Default', 'Night', 'Dusk']);
  assert.equal(model.state.inUse, 'Dusk');
  assert.equal(model.state.current['--color-bg'], '#112233');
  assert.equal(model.state.conflict, null);
});

test('FR-144: T25: with edits, a change to ANOTHER palette keeps the edits and the preview; only the list moves', async () => {
  const { model, files, store } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  const mine = model.state.current['--color-bg'];

  files.set('Default', { '--color-bg': '#abcdef' });
  store.active = 'Night';
  await model.refresh();

  assert.equal(model.state.conflict, null, 'no notice: it is not the edited palette');
  assert.equal(model.state.inUse, 'Night');
  assert.equal(model.state.current['--color-bg'], mine);
  assert.equal(model.dirty(), true);
});

test('FR-144: T25: the edited palette changed elsewhere: a notice; Keep mine keeps the edits and Save overwrites', async () => {
  const { model, files, store } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  const mine = model.state.current['--color-bg'];

  files.set('Night', { '--color-bg': '#445566' });
  await model.refresh();
  assert.equal(model.state.conflict, 'changed');
  assert.equal(model.state.current['--color-bg'], mine, 'edits are never overwritten');

  await model.refresh();   // asking again does not lose the choice to make
  assert.equal(model.state.conflict, 'changed');

  model.keepMine();
  assert.equal(model.state.conflict, null);
  await model.refresh();
  assert.equal(model.state.conflict, null, 'the same change is not announced twice');
  assert.equal(model.state.current['--color-bg'], mine);

  assert.equal(await model.save(), true);
  assert.equal(files.get('Night')['--color-bg'], mine);
  assert.ok(store.calls.includes('put Night'));
});

test('FR-144: T25: Load theirs drops the edits for the palette as it is now', async () => {
  const { model, files } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  files.set('Night', { '--color-bg': '#445566' });
  await model.refresh();

  await model.loadTheirs();

  assert.equal(model.state.conflict, null);
  assert.equal(model.state.current['--color-bg'], '#445566');
  assert.equal(model.dirty(), false);
});

test('FR-144: T25: deleted or renamed elsewhere: a notice; Keep mine and Save create it again under the shown name', async () => {
  const { model, files } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  const mine = model.state.current['--color-bg'];

  files.delete('Night');                                   // deleted (or renamed) on another screen
  await model.refresh();
  assert.equal(model.state.conflict, 'gone');
  assert.equal(model.state.selected, 'Night', 'the tab still shows its name');

  model.keepMine();
  assert.equal(await model.save(), true);
  assert.equal(files.get('Night')['--color-bg'], mine, 'created again under the same name');
  assert.equal(model.state.conflict, null);
});

test('FR-144: T25: Load theirs after a delete goes to the palette in use now', async () => {
  const { model, files, store } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  files.delete('Night');
  await model.refresh();

  await model.loadTheirs();

  assert.equal(model.state.selected, store.active);
  assert.equal(model.state.conflict, null);
});

test('FR-144: T25: Undo with a notice showing returns to the file as it is now', async () => {
  const { model, files } = await make();
  await model.select('Night');
  model.setBox('--color-bg', 'r', '9');
  files.set('Night', { '--color-bg': '#445566' });
  await model.refresh();

  await model.undo();

  assert.equal(model.state.conflict, null);
  assert.equal(model.state.current['--color-bg'], '#445566');
});

test('FR-144: T25: the Colours tab shows the notice and its two buttons', () => {
  const html = readFileSync(new URL('../settings.html', import.meta.url), 'utf8');
  assert.match(html, /id="palette-conflict"[\s\S]*This palette was changed on another screen\.[\s\S]*Load theirs[\s\S]*Keep mine/);
  const editor = readFileSync(new URL('./paletteEditor.js', import.meta.url), 'utf8');
  assert.match(editor, /addEventListener\(PALETTE_APPLIED_EVENT/);
});

// ── §13: built-in palettes (A13.1, A13.4) ───────────────────────────────────────────────────────────

test('FR-144: T30: the list says which palettes are built in and changed; Reset is for a built-in with edits', async () => {
  const { model, store, files } = await make();
  files.set('Navy blue', { '--color-bg': '#001133' });
  store.builtIns.add('Navy blue');
  await model.load();

  assert.equal(model.isBuiltIn(), true);          // Default
  assert.equal(model.canReset(), false);

  await model.select('Navy blue');
  assert.equal(model.isBuiltIn(), true, 'Rename and Delete are off for any built-in');
  assert.equal(model.canReset(), false, 'nothing stored: nothing to reset');

  store.changed.add('Navy blue');
  await model.load('Navy blue');
  assert.equal(model.canReset(), true);

  await model.select('Night');
  assert.equal(model.isBuiltIn(), false);
  assert.equal(model.canReset(), false);
});

test('FR-144: T30: Reset names the selected built-in and keeps it selected', async () => {
  const { model, store, files } = await make();
  files.set('Navy blue', { '--color-bg': '#112233' });
  store.builtIns.add('Navy blue'); store.changed.add('Navy blue');
  await model.load('Navy blue');

  await model.reset();

  assert.deepEqual(store.calls, ['reset Navy blue']);
  assert.equal(model.state.selected, 'Navy blue');
  assert.equal(model.canReset(), false);
});

test('FR-144: the list shows (built-in) and (changed), and Reset is enabled by the model', () => {
  const editor = readFileSync(new URL('./paletteEditor.js', import.meta.url), 'utf8');
  assert.match(editor, /' \(built-in\)'/);
  assert.match(editor, /' \(changed\)'/);
  assert.match(editor, /buttons\.reset\.disabled\s*=\s*!model\.canReset\(\)/);
  assert.match(editor, /paletteUrl\(name, 'reset'\)/);
});

// ── The idle TX text: a colour with a derived default (dev-task idle-tx-colour-and-neon) ───────────────

const IDLE = '--color-tx-idle-text';

test('FR-145: the idle TX token is derived from the text colour and is not an accepted palette value on its own', () => {
  const t = tokens.find((x) => x.token === IDLE);
  assert.equal(t.group, 'Transmit');
  assert.deepEqual(t.derived, { from: '--color-text', alpha: 0.4 });
  assert.match(t.default, /^color-mix\(in srgb, var\(--color-text\) 40%, transparent\)$/);
});

test('FR-145: the editor shows the computed idle colour in its boxes, without an error and without a change', async () => {
  const { model } = await make();

  assert.deepEqual(model.state.boxes.get(IDLE), { r: '230', g: '237', b: '243', a: '0.4' }, 'the text colour at 40 %');
  assert.equal(model.state.errors.size, 0);
  assert.equal(model.dirty(), false);
  assert.equal(model.canSave(), false);
});

test('FR-145: Save with the idle token untouched does not write it, whatever else was changed', async () => {
  const { model, files } = await make();
  await model.select('Night');
  model.setBox('--color-accent', 'r', '9');

  assert.equal(await model.save(), true);

  assert.ok(!(IDLE in files.get('Night')), 'the derived colour is not stored');
  assert.ok('--color-accent' in files.get('Night'));
});

test('FR-145: an untouched idle colour follows a change of the text colour, and is still not changed or saved', async () => {
  const { model, files } = await make();
  await model.select('Night');

  model.setBox('--color-text', 'r', '10'); model.setBox('--color-text', 'g', '20'); model.setBox('--color-text', 'b', '30');

  assert.deepEqual(model.state.boxes.get(IDLE), { r: '10', g: '20', b: '30', a: '0.4' });
  assert.equal(model.state.errors.size, 0);
  assert.equal(await model.save(), true);
  assert.ok('--color-text' in files.get('Night'));
  assert.ok(!(IDLE in files.get('Night')));
});

test('FR-145: the idle colour is stored only when the operator changes it; typing the computed value back un-changes it', async () => {
  const { model, files } = await make();
  await model.select('Night');

  model.setBox(IDLE, 'r', '1');
  assert.equal(model.dirty(), true);
  model.setBox('--color-text', 'r', '99');        // no longer follows: it is the operator's now
  assert.equal(model.state.boxes.get(IDLE).r, '1');
  assert.equal(await model.save(), true);
  assert.match(files.get('Night')[IDLE], /^rgba\(1, 237, 243, 0\.4\)$/);

  // typing the computed colour into an untouched one leaves nothing to save
  const again = await make();
  await again.model.select('Night');
  again.model.setBox(IDLE, 'r', '230');
  assert.equal(again.model.dirty(), false);
});

test('FR-145: the preview leaves an untouched derived colour to the style sheet', () => {
  const editor = readFileSync(new URL('./paletteEditor.js', import.meta.url), 'utf8');
  assert.match(editor, /state\.derived\.has\(token\)\) style\.removeProperty\(token\)/);
});

test('FR-145: the idle TX lines follow the palette: a token, no fixed opacity, the active one keeps its accent', () => {
  const css = readFileSync(new URL('../css/app.css', import.meta.url), 'utf8');
  assert.match(css, /\.tx-msg-muted \.tx-msg-text \{\s*color: var\(--color-tx-idle-text\);/);
  assert.doesNotMatch(css, /\.tx-msg-muted \.tx-msg-text \{[^}]*opacity/);
  assert.match(css, /\.tx-msg-muted\.tx-msg-active \.tx-msg-text \{\s*color: color-mix\(in srgb, var\(--color-accent\) 40%, transparent\)/);
});
