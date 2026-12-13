/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { applyActivePalette, applyEverywhere, clearPreviewProperties, watchPalette, wantsBuiltIn,
  PALETTE_APPLIED_EVENT, PALETTE_CSS_URL, PALETTE_EVENT, PALETTE_RECHECK_MS, STYLE_ID } from './paletteLoader.js';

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
  assert.deepEqual(win.events, [PALETTE_EVENT, PALETTE_APPLIED_EVENT]);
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

// ── A12.1, A12.2, A12.4: the notice, the ETag re-check and ?palette=default ────────────────────────────

/** A window whose daemon serves `css` under an ETag that follows it, and answers 304 to a matching one. */
function servedWindow(options = {}) {
  const served = { css: ':root { --color-bg: #000; }', etag: '"a"' };
  const win = fakeWindow(options);
  win.served = served;
  win.fetch = async (url, init) => {
    win.requests.push({ url, init });
    if (init.headers['If-None-Match'] === served.etag) return { ok: false, status: 304, headers: new Map() };
    return { ok: true, status: 200, text: async () => served.css, headers: new Map([['ETag', served.etag]]) };
  };
  return win;
}

test('FR-144: T23: on the notice every window fetches again, applies, and raises the event that rebuilds the waterfall table', async () => {
  const main = servedWindow();
  const frame = servedWindow({ search: '?embedded=1' });
  await applyEverywhere([main, frame], 'Q-pass');
  main.events.length = 0; frame.events.length = 0;
  main.served.css = frame.served.css = ':root { --color-bg: #123; }';
  main.served.etag = frame.served.etag = '"b"';

  await applyEverywhere([main, frame], 'Q-pass');

  for (const win of [main, frame]) {
    assert.equal(win.elements.get(STYLE_ID).textContent, ':root { --color-bg: #123; }');
    assert.ok(win.events.includes(PALETTE_EVENT), 'main.js repaints and rebuilds the table on this event');
  }
  const mainSource = readFileSync(new URL('./main.js', import.meta.url), 'utf8');
  assert.match(mainSource, /event\.type === 'paletteChanged'[\s\S]{0,400}applyEverywhere\(\[window, \.\.\.frames\]/);
  assert.match(mainSource, /addEventListener\(PALETTE_EVENT, \(\) => renderer\.refreshPalette\(\)\)/);
  assert.match(mainSource, /event\.type === 'stateChanged'\) \{\s*refreshConfigDerivedState\(\);\s*return;\s*\}/, "FR-130's handler is as it was");
});

test('FR-144: T24: a second look at an unchanged palette sends the ETag and applies nothing; a change is applied', async () => {
  const win = servedWindow();
  assert.equal(await applyActivePalette(win, null), true);
  assert.equal(win.requests[0].init.headers['If-None-Match'], undefined);
  win.events.length = 0;

  assert.equal(await applyActivePalette(win, null), false);
  assert.equal(win.requests[1].init.headers['If-None-Match'], '"a"');
  assert.deepEqual(win.events, [], 'a 304 touches nothing');

  win.served.css = ':root { --color-bg: #fff; }';   // a hand edit
  win.served.etag = '"c"';
  assert.equal(await applyActivePalette(win, null), true);
  assert.equal(win.elements.get(STYLE_ID).textContent, ':root { --color-bg: #fff; }');
});

/** A window with a visibility state, listeners and a timer the test turns by hand. */
function watchedWindow(options) {
  const win = servedWindow(options);
  const listeners = { window: new Map(), document: new Map() };
  const on = (side) => (type, fn) => listeners[side].set(type, fn);
  const off = (side) => (type) => listeners[side].delete(type);
  win.addEventListener = on('window'); win.removeEventListener = off('window');
  win.document.addEventListener = on('document'); win.document.removeEventListener = off('document');
  win.document.visibilityState = 'hidden';
  const timer = { fn: null, ms: null, cleared: false };
  const timers = {
    setInterval: (fn, ms) => { timer.fn = fn; timer.ms = ms; return 7; },
    clearInterval: (id) => { assert.equal(id, 7); timer.cleared = true; },
  };
  return { win, listeners, timer, timers };
}

/** Lets the fetch the check started finish: the check is a promise chain, not a clock. */
const settle = () => new Promise((resolve) => setImmediate(resolve));

test('FR-144: T24: the re-check runs every 10 s (fake timer), when the page becomes visible and when it gains focus', async () => {
  const { win, listeners, timer, timers } = watchedWindow();
  const stop = watchPalette(win, () => 'Q-pass', timers);
  assert.equal(timer.ms, PALETTE_RECHECK_MS);
  assert.equal(PALETTE_RECHECK_MS, 10_000);

  timer.fn(); await settle();
  assert.equal(win.requests.length, 1);

  listeners.document.get('visibilitychange')();   // still hidden: nothing
  await settle();
  assert.equal(win.requests.length, 1);
  win.document.visibilityState = 'visible';
  listeners.document.get('visibilitychange')(); await settle();
  assert.equal(win.requests.length, 2);
  listeners.window.get('focus')(); await settle();
  assert.equal(win.requests.length, 3);

  stop();
  assert.equal(timer.cleared, true);
  assert.equal(listeners.window.size + listeners.document.size, 0);
});

test('FR-144: T26: with ?palette=default nothing is fetched or applied, not on the notice and not on the re-check', async () => {
  for (const options of [{ search: '?palette=default' }, { search: '?embedded=1', parentSearch: '?palette=default' }]) {
    const { win, listeners, timer, timers } = watchedWindow(options);
    watchPalette(win, () => 'Q-pass', timers);

    timer.fn();
    win.document.visibilityState = 'visible';
    listeners.document.get('visibilitychange')();
    listeners.window.get('focus')();
    await applyEverywhere([win], 'Q-pass');
    await settle();

    assert.equal(win.requests.length, 0);
    assert.equal(win.elements.size, 0);
  }
});

test('FR-144: every page that loads the palette also re-checks it', () => {
  const boot = readFileSync(new URL('./paletteBoot.js', import.meta.url), 'utf8');
  assert.match(boot, /watchPalette\(window, getApiKey\)/);
});
