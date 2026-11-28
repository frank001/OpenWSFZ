/**
 * #306 (waterfall-time-axis, FR-110): Playwright acceptance for the waterfall "Time scale" control.
 *
 * Not part of `dotnet test` or CI (HK-007: Playwright is fetched on demand). It drives a real Chromium
 * against a running daemon, so it needs one, on an ISOLATED config and port (never the station's):
 *
 *   OpenWSFZ.Daemon.exe --port 18306 --config <scratch>/config.json     (web/ copied next to the executable)
 *   with e.g.  { "port": 18306, "decodingEnabled": false }
 *   npm install playwright   (in a scratch directory)
 *   BASE_URL=http://127.0.0.1:18306 SHOTS=<dir> node waterfall-time-scale.playwright.mjs
 *
 * Exit code 0 = every check passed. The script CHANGES the daemon's audio-offset state (cursor clicks post
 * it), so it must be isolated. The WebSocket is proxied (page.routeWebSocket) so spectrum frames are injected
 * deterministically; the page's clock is faked through `window.__fakeNow` so the cycle markers are exact.
 * No audio device or radio is needed. NFR-021: no callsigns appear at all.
 *
 * Tests that do not flake (TESTING_STRATEGY.md section 11): every wait is on a positive condition
 * (waitForFunction / poll), never a fixed delay.
 */

import { chromium } from 'playwright';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';

const BASE  = process.env.BASE_URL ?? 'http://127.0.0.1:18306';
const SHOTS = process.env.SHOTS ?? '.';
mkdirSync(SHOTS, { recursive: true });

const STEP_TIMEOUT_MS = 20_000;
const STORAGE_KEY     = 'owsfz.waterfall.linesPerRow';
const BIN_COUNT       = 100;
const CYCLE_MS        = 15_000;
const PANEL_HEIGHT_PX = 300;                  // the panel is 30 % of the viewport height
const STATUS_BAR_PX    = 37;                   // #app is 100vh minus the status bar
const VIEWPORT        = { width: 1400, height: PANEL_HEIGHT_PX * 10 / 3 + STATUS_BAR_PX };   // panel = 30 % of #app
const SAMPLE_X        = 10;                   // a column away from the cursors and the axis ticks
const MARKER_ALPHA    = 0.35;
const TOLERANCE       = 2;                    // blended-colour rounding, per channel
const FREQ_TOLERANCE_HZ = 6;                  // one click is one pixel wide at about 2 Hz per pixel

let failures = 0;
function check(name, ok, detail = '') {
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${ok ? '' : `  -- ${detail}`}`);
  if (!ok) failures++;
}

/** Same gradient as the page's colormap(), re-stated here so the test does not import the code under test. */
function colormap(v) {
  if (v < 64)  return [0, 0, Math.round(v / 64 * 255)];
  if (v < 128) return [0, Math.round((v - 64) / 64 * 255), 255];
  if (v < 192) { const t = (v - 128) / 64; return [Math.round(t * 255), 255, Math.round((1 - t) * 255)]; }
  return [255, 255, Math.round((v - 192) / 63 * 255)];
}
const blend = (c) => c.map((x) => Math.round(x * (1 - MARKER_ALPHA) + 255 * MARKER_ALPHA));
const near = (a, b, tol) => a.every((x, i) => Math.abs(x - b[i]) <= tol);

const browser = await chromium.launch({ channel: 'chromium' });

/**
 * A fresh browser context (so localStorage starts empty) with the page clock controllable and, optionally,
 * a seeded localStorage value or a localStorage that throws.
 */
async function openPage({ stored = null, storageThrows = false } = {}) {
  const context = await browser.newContext({ viewport: VIEWPORT });
  await context.addInitScript(({ key, stored, storageThrows }) => {
    const realNow = Date.now.bind(Date);
    Date.now = () => (typeof window.__fakeNow === 'number' ? window.__fakeNow : realNow());
    if (storageThrows) {
      Object.defineProperty(window, 'localStorage', { get() { throw new DOMException('blocked', 'SecurityError'); } });
    } else if (stored !== null) {
      try { if (!sessionStorage.getItem('__seeded')) { localStorage.setItem(key, stored); sessionStorage.setItem('__seeded', '1'); } } catch { /* ignore */ }
    }
  }, { key: STORAGE_KEY, stored, storageThrows });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  let wsToPage = null;
  await page.routeWebSocket(/\/api\/v1\/ws/, (ws) => {
    wsToPage = ws;
    const server = ws.connectToServer();
    server.onMessage((msg) => ws.send(msg));
    ws.onMessage((msg) => server.send(msg));
    ws.onClose(() => server.close());
    server.onClose(() => ws.close());
  });
  await page.goto(BASE + '/');
  await page.waitForFunction(() => document.getElementById('ws-state')?.textContent === 'Connected',
    null, { timeout: STEP_TIMEOUT_MS });
  return {
    context, page, errors,
    inject: (frame) => wsToPage.send(JSON.stringify(frame)),
    reload: async () => {
      await page.reload();
      await page.waitForFunction(() => document.getElementById('ws-state')?.textContent === 'Connected',
        null, { timeout: STEP_TIMEOUT_MS });
    },
  };
}

/** Colour of the visible canvas at (x, row) as [r, g, b]. */
const pixel = (page, x, row) => page.evaluate(([x, row]) => {
  const c = document.getElementById('waterfall');
  const d = c.getContext('2d').getImageData(x, row, 1, 1).data;
  return [d[0], d[1], d[2]];
}, [x, row]);

/** Value of line i: distinct per line and rising, so "the max of a group so far" is the newest line. */
const valueOf = (i) => 20 + 5 * i;

/** Injects line i at fake time `nowMs` and waits until row 0 shows its colour at SAMPLE_X. */
async function injectLine(t, i, nowMs) {
  await t.page.evaluate((ms) => { window.__fakeNow = ms; }, nowMs);
  t.inject({ type: 'spectrum', payload: new Array(BIN_COUNT).fill(valueOf(i)) });
  // Row 0 shows the line's colour, or its blend with the marker when this line is the first of a new slot at x2+.
  const plain = colormap(valueOf(i));
  const marked = blend(plain);
  await t.page.waitForFunction(([x, plain, marked, tol]) => {
    const c = document.getElementById('waterfall');
    const d = c.getContext('2d').getImageData(x, 0, 1, 1).data;
    const is = (want, t) => want.every((v, k) => Math.abs(d[k] - v) <= t);
    return is(plain, 0) || is(marked, tol);
  }, [SAMPLE_X, plain, marked, TOLERANCE], { timeout: STEP_TIMEOUT_MS, polling: 'raf' });
}

const selectValue = (page) => page.$eval('#waterfall-scale', (s) => s.value);
const stored      = (page) => page.evaluate((k) => { try { return localStorage.getItem(k); } catch { return 'THROWS'; } }, STORAGE_KEY);

// ── T1: the control ─────────────────────────────────────────────────────────────────────────────────────
{
  const t = await openPage();
  const opts = await t.page.$$eval('#waterfall-scale option', (o) => o.map((x) => x.value));
  check('T1 the select exists and offers 1, 2, 3, 4, 6', JSON.stringify(opts) === JSON.stringify(['1', '2', '3', '4', '6']), JSON.stringify(opts));
  const label = await t.page.$eval('label[for="waterfall-scale"]', (l) => l.textContent.trim());
  check('T1 it is labelled "Time scale"', label === 'Time scale', label);
  check('T1 the default is x1 with nothing stored', (await selectValue(t.page)) === '1' && (await stored(t.page)) === null);
  const hover = await t.page.$eval('#waterfall-scale option[value="6"]', (o) => o.title);
  check('T1 an option\'s hover text states the history it shows', /min .* of history/.test(hover) || /s of history/.test(hover), hover);
  const panel = await t.page.$eval('#waterfall-panel', (p) => Math.round(p.getBoundingClientRect().height));
  check(`T1 the panel is ${PANEL_HEIGHT_PX} px high as before`, panel === PANEL_HEIGHT_PX, String(panel));
  await t.page.screenshot({ path: join(SHOTS, 'x1.png') });
  check('T1 no page error', t.errors.length === 0, t.errors.join(' | '));
  await t.context.close();
}

// ── T2: the choice survives a reload ───────────────────────────────────────────────────────────────────
{
  const t = await openPage();
  await t.page.selectOption('#waterfall-scale', '4');
  check('T2 choosing x4 stores "4"', (await stored(t.page)) === '4', String(await stored(t.page)));
  await t.reload();
  check('T2 after a reload the select shows x4', (await selectValue(t.page)) === '4', await selectValue(t.page));
  // And the scale really is 4: eight lines (absolute 0..7) are two rows, group 1 on top, group 0 below, black under.
  for (let i = 0; i < 8; i++) await injectLine(t, i, 1_000_000 + i * 171);
  const rows = [await pixel(t.page, SAMPLE_X, 0), await pixel(t.page, SAMPLE_X, 1), await pixel(t.page, SAMPLE_X, 2)];
  check('T2 at x4 eight lines make exactly two rows (max of 4..7 on top, max of 0..3 below, black under)',
    near(rows[0], colormap(valueOf(7)), 0) && near(rows[1], colormap(valueOf(3)), 0) && near(rows[2], [0, 0, 0], 0),
    JSON.stringify(rows));
  await t.context.close();
}

// ── T3: a stored invalid value loads at x1 ──────────────────────────────────────────────────────────────
{
  const t = await openPage({ stored: '5' });
  check('T3 a stored "5" loads at x1', (await selectValue(t.page)) === '1', await selectValue(t.page));
  check('T3 nothing was written back', (await stored(t.page)) === '5', String(await stored(t.page)));
  await t.context.close();
}

// ── T4: localStorage that throws ────────────────────────────────────────────────────────────────────────
{
  const t = await openPage({ storageThrows: true });
  check('T4 with a throwing localStorage the page loads at x1', (await selectValue(t.page)) === '1');
  await t.page.selectOption('#waterfall-scale', '2');
  for (let i = 0; i < 4; i++) await injectLine(t, i, 1_000_000 + i * 171);
  const rows = [await pixel(t.page, SAMPLE_X, 0), await pixel(t.page, SAMPLE_X, 1), await pixel(t.page, SAMPLE_X, 2)];
  check('T4 the select still changes the scale for the session (four lines at x2 are two rows)',
    near(rows[0], colormap(valueOf(3)), 0) && near(rows[1], colormap(valueOf(1)), 0) && near(rows[2], [0, 0, 0], 0),
    JSON.stringify(rows));
  check('T4 no error reached the page', t.errors.length === 0, t.errors.join(' | '));
  await t.context.close();
}

// ── T5: cycle markers at x6, none at x1 ─────────────────────────────────────────────────────────────────
{
  const t = await openPage();
  await t.page.selectOption('#waterfall-scale', '6');
  // 18 lines: 0..5 in slot S, 6..17 in slot S+1. Group 1 holds the first line of the new slot (line 6); the newest
  // group is 2, so that row is row 1.
  const slot = 66_666;                                          // a fixed UTC slot number
  const base = slot * CYCLE_MS;
  for (let i = 0; i < 18; i++) {
    const nowMs = i < 6 ? base + 2_000 + i * 171 : base + CYCLE_MS + 2_000 + (i - 6) * 171;
    await injectLine(t, i, nowMs);
  }
  const plain  = colormap(valueOf(11));                         // row 1 is the max of lines 6..11
  const row0   = await pixel(t.page, SAMPLE_X, 0);
  const row1   = await pixel(t.page, SAMPLE_X, 1);
  const row2   = await pixel(t.page, SAMPLE_X, 2);
  check('T5 x6: the marker is drawn over the top edge of the row of the first line of the new slot',
    near(row1, blend(plain), TOLERANCE), `row1=${JSON.stringify(row1)} expected~${JSON.stringify(blend(plain))}`);
  check('T5 x6: the rows around it are not marked',
    near(row0, colormap(valueOf(17)), 0) && near(row2, colormap(valueOf(5)), 0), `row0=${JSON.stringify(row0)} row2=${JSON.stringify(row2)}`);
  await t.page.screenshot({ path: join(SHOTS, 'x6.png') });
  await t.page.selectOption('#waterfall-scale', '1');
  await t.page.waitForFunction(([x, r, g, b]) => {
    const c = document.getElementById('waterfall');
    const d = c.getContext('2d').getImageData(x, 1, 1, 1).data;
    return d[0] === r && d[1] === g && d[2] === b;
  }, [SAMPLE_X, ...colormap(valueOf(16))], { timeout: STEP_TIMEOUT_MS, polling: 'raf' });
  // At x1 line 6 (the first of the new slot) is row 11 and must be its plain colour: no marker at scale 1.
  const row11 = await pixel(t.page, SAMPLE_X, 11);
  check('T5 x1: no marker (the row of the first line of the new slot is its plain colour)',
    near(row11, colormap(valueOf(6)), 0), `row11=${JSON.stringify(row11)}`);
  check('T5 no page error', t.errors.length === 0, t.errors.join(' | '));
  await t.context.close();
}

// ── T6: waterfall-cursors regression at x1 and x6 ───────────────────────────────────────────────────────
async function cursorChecks(t, scaleLabel) {
  const box = await t.page.$eval('#waterfall', (c) => { const r = c.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; });
  const at = (hz) => ({ x: box.x + (hz / 3000) * box.w, y: box.y + box.h / 2 });
  /** page.mouse.click has no `modifiers` option: hold the key around the click. */
  const click = async (p, { button = 'left', modifiers = [] } = {}) => {
    for (const m of modifiers) await t.page.keyboard.down(m);
    try { await t.page.mouse.click(p.x, p.y, { button }); }
    finally { for (const m of modifiers) await t.page.keyboard.up(m); }
  };
  const readout = (id) => t.page.$eval(id, (e) => parseInt(e.textContent, 10));
  const waitReadout = async (id, hz, name) => {
    try {
      await t.page.waitForFunction(([id, hz, tol]) => Math.abs(parseInt(document.querySelector(id).textContent, 10) - hz) <= tol,
        [id, hz, FREQ_TOLERANCE_HZ], { timeout: STEP_TIMEOUT_MS });
      check(`T6 [${scaleLabel}] ${name}`, true);
    } catch { check(`T6 [${scaleLabel}] ${name}`, false, `readout ${await readout(id)} Hz, wanted ${hz}`); }
  };

  const txBefore = await readout('#tx-freq-display');
  let p = at(900);
  await click(p, { modifiers: ['Control'] });
  await waitReadout('#rx-freq-display', 900, 'Ctrl-click sets RX');
  check(`T6 [${scaleLabel}] Ctrl-click leaves TX alone`, (await readout('#tx-freq-display')) === txBefore,
    `${txBefore} -> ${await readout('#tx-freq-display')}`);

  p = at(2100);
  await click(p, { button: 'right', modifiers: ['Control'] });
  await waitReadout('#tx-freq-display', 2100, 'Ctrl-right-click sets TX');

  p = at(1200);
  await click(p, { modifiers: ['Shift'] });
  await waitReadout('#rx-freq-display', 1200, 'Shift-click sets RX ...');
  await waitReadout('#tx-freq-display', 1200, '... and TX');

  const before = [await readout('#rx-freq-display'), await readout('#tx-freq-display')];
  p = at(300);
  await click(p);
  await t.page.evaluate(() => new Promise((res) => requestAnimationFrame(() => requestAnimationFrame(res))));
  const after = [await readout('#rx-freq-display'), await readout('#tx-freq-display')];
  check(`T6 [${scaleLabel}] an unmodified click changes nothing`, JSON.stringify(before) === JSON.stringify(after), `${before} -> ${after}`);
}
{
  const t = await openPage();
  await cursorChecks(t, 'x1');
  await t.page.selectOption('#waterfall-scale', '6');
  await cursorChecks(t, 'x6');
  check('T6 no page error', t.errors.length === 0, t.errors.join(' | '));
  await t.context.close();
}

await browser.close();
console.log(failures === 0 ? '\nALL CHECKS PASSED' : `\n${failures} CHECK(S) FAILED`);
process.exit(failures === 0 ? 0 : 1);
