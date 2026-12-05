/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { applyActivePalette, clearPreviewProperties, wantsBuiltIn, PALETTE_CSS_URL, PALETTE_EVENT, STYLE_ID } from './paletteLoader.js';

/** A window with just what the loader uses. */
function fakeWindow({ search = '', parentSearch = null, response = { ok: true, text: async () => ':root{}' } } = {}) {
  const elements = new Map();
  const win = {
    location: { search },
    events: [],
    requests: [],
    Event: class { constructor(type) { this.type = type; } },
    dispatchEvent(e) { this.events.push(e.type); },
    fetch: async (url, init) => { win.requests.push({ url, init }); if (response instanceof Error) throw response; return response; },
    document: {
      getElementById: (id) => elements.get(id) ?? null,
      createElement: () => ({ textContent: '' }),
      head: { appendChild: (el) => elements.set(el.id, el) },
    },
    elements,
  };
  win.parent = parentSearch === null ? win : { location: { search: parentSearch } };
  return win;
}

test('FR-145: K2: the CSS is fetched with the API key in a header and injected', async () => {
  const win = fakeWindow({ response: { ok: true, text: async () => ':root { --color-bg: #000; }' } });

  assert.equal(await applyActivePalette(win, 'Q-pass'), true);

  assert.equal(win.requests[0].url, PALETTE_CSS_URL);
  assert.deepEqual(win.requests[0].init.headers, { 'X-Api-Key': 'Q-pass' });
  assert.ok(!win.requests[0].url.includes('Q-pass'), 'never in the URL');
  assert.equal(win.elements.get(STYLE_ID).textContent, ':root { --color-bg: #000; }');
  assert.deepEqual(win.events, [PALETTE_EVENT]);
});

test('FR-145: K2: a 401 or a failed fetch applies nothing and does not redirect', async () => {
  for (const response of [{ ok: false, status: 401 }, new Error('offline')]) {
    const win = fakeWindow({ response });
    win.location.href = 'x';
    assert.equal(await applyActivePalette(win, null), false);
    assert.equal(win.elements.size, 0);
    assert.equal(win.location.href, 'x');
    assert.deepEqual(win.requests[0].init.headers, {});
  }
  const source = readFileSync(new URL('./paletteLoader.js', import.meta.url), 'utf8');
  assert.doesNotMatch(source, /redirectToLogin|fetchJson|location\.href|location\.assign/);
});

test('FR-145: K2: ?palette=default here or in the parent window applies nothing', async () => {
  for (const options of [{ search: '?palette=default' }, { search: '?embedded=1', parentSearch: '?palette=default' }]) {
    const win = fakeWindow(options);
    assert.equal(wantsBuiltIn(win), true);
    assert.equal(await applyActivePalette(win, null), false);
    assert.equal(win.requests.length, 0);
  }
  assert.equal(wantsBuiltIn(fakeWindow({ search: '?palette=other', parentSearch: '?embedded=1' })), false);
});

test('FR-145: clearing a preview removes the colour tokens only', () => {
  const props = new Map([['--color-bg', '#000'], ['--wf-stop-1', '#111'], ['--phone-bar-height', '10px']]);
  const style = { removeProperty: (n) => props.delete(n), [Symbol.iterator]: () => [...props.keys()][Symbol.iterator]() };
  clearPreviewProperties({ document: { documentElement: { style } } });
  assert.deepEqual([...props.keys()], ['--phone-bar-height']);
});

test('FR-145: every page but the sign-in page loads the palette after the style sheet', () => {
  for (const page of ['index', 'settings', 'logs', 'radio']) {
    const html = readFileSync(new URL(`../${page}.html`, import.meta.url), 'utf8');
    const css = html.indexOf('css/app.css');
    const boot = html.indexOf('js/paletteBoot.js');
    assert.ok(css > 0 && boot > css && boot < html.indexOf('</head>'), page);
  }
  assert.doesNotMatch(readFileSync(new URL('../login.html', import.meta.url), 'utf8'), /paletteBoot/);
});
