/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createTokenReader, parseColour, readWaterfallStops } from './paletteTokens.js';
import { createColormapLut, DEFAULT_STOPS } from './waterfallHistory.js';

const css      = readFileSync(new URL('../css/app.css', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const list     = JSON.parse(readFileSync(new URL('../palette-tokens.json', import.meta.url), 'utf8')).tokens;
const rootAt   = css.indexOf(':root');
const rootEnd  = css.indexOf('\n}\n', rootAt) + 3;
const root     = css.slice(rootAt, rootEnd);
const outside  = css.slice(0, rootAt) + css.slice(rootEnd);
const LITERAL  = /#[0-9a-fA-F]{3,8}(?![\w-])|rgba?\([^)]*\)|hsla?\([^)]*\)/g;
const defaults = Object.fromEntries([...root.matchAll(/^\s*(--(?:color|wf-stop)[a-z0-9-]*):\s*([^;]+);/gm)].map((m) => [m[1], m[2].trim()]));

/** The colour map as it was before FR-146, for T13. */
function oldColormap(v) {
  if (v < 64) return [0, 0, Math.round((v / 64) * 255)];
  if (v < 128) return [0, Math.round(((v - 64) / 64) * 255), 255];
  if (v < 192) { const t = (v - 128) / 64; return [Math.round(t * 255), 255, Math.round((1 - t) * 255)]; }
  return [255, 255, Math.round(((v - 192) / (255 - 192)) * 255)];
}

/** The five stops before spec section 10: black, blue, cyan, yellow, white. */
const OLD_STOPS = [[0, 0, 0], [0, 0, 255], [0, 255, 255], [255, 255, 0], [255, 255, 255]];

test('FR-146: T13a: from the earlier stops the table equals the earlier colour map: the interpolation is unchanged', () => {
  const lut = createColormapLut(OLD_STOPS);
  for (let v = 0; v < 256; v++) assert.deepEqual([...lut.slice(v * 3, v * 3 + 3)], oldColormap(v), `entry ${v}`);
});

test('FR-146: T13b: the built-in map is the green one, exact at 0/64/128/192/255 and straight lines between', () => {
  const green = [[0, 0, 0], [0, 70, 30], [0, 150, 70], [80, 230, 80], [230, 255, 230]];
  const places = [0, 64, 128, 192, 255];
  // The same table from the script's fallback and from the tokens in app.css.
  for (const lut of [createColormapLut(), createColormapLut(readWaterfallStops((name) => defaults[name]))]) {
    const entry = (v) => [...lut.slice(v * 3, v * 3 + 3)];
    places.forEach((v, i) => assert.deepEqual(entry(v), green[i], `entry ${v}`));
    for (let s = 0; s < 4; s++) {
      for (let v = places[s]; v <= places[s + 1]; v++) {
        const t = (v - places[s]) / (places[s + 1] - places[s]);
        assert.deepEqual(entry(v), green[s].map((c, i) => Math.round(c + (green[s + 1][i] - c) * t)), `entry ${v}`);
      }
    }
  }
});

test('FR-146: changed stops change the table; an unreadable one keeps the built-in colour', () => {
  const stops = readWaterfallStops((name) => ({ '--wf-stop-0': '#102030', '--wf-stop-4': 'nonsense' }[name] ?? ''));
  assert.deepEqual(stops[0], [16, 32, 48]);
  assert.deepEqual(stops[4], DEFAULT_STOPS[4]);
  assert.deepEqual([...createColormapLut(stops).slice(0, 3)], [16, 32, 48]);
});

test('FR-146: the four colour forms are read', () => {
  assert.deepEqual(parseColour('#0af'), [0, 170, 255]);
  assert.deepEqual(parseColour('#0d1117'), [13, 17, 23]);
  assert.deepEqual(parseColour('#0d111780'), [13, 17, 23]);
  assert.deepEqual(parseColour('rgba(40, 160, 130, 0.18)'), [40, 160, 130]);
  for (const bad of ['', 'red', '#12', 'rgba(300, 0, 0, 1)', 'url(x)']) assert.equal(parseColour(bad), null, bad);
});

test('FR-146: an empty answer is not kept', () => {
  const answers = ['', ' #fff '];
  const token = createTokenReader(() => ({ getPropertyValue: () => answers.shift() ?? '#000' }));
  assert.equal(token('--x'), '');
  assert.equal(token('--x'), '#fff');
  assert.equal(token('--x'), '#fff');
});

test('FR-146: T15: no colour literal in app.css outside :root, nor in spectrum.js', () => {
  const withoutComments = outside.replace(/\/\*[\s\S]*?\*\//g, '');
  const declarations = withoutComments.match(/:[^;{}]*;/g) ?? [];
  assert.deepEqual(declarations.flatMap((d) => d.match(LITERAL) ?? []), []);
  const spectrum = readFileSync(new URL('./spectrum.js', import.meta.url), 'utf8');
  assert.deepEqual(spectrum.match(/'#[0-9a-fA-F]{3,8}'|rgba?\(|hsla?\(/g) ?? [], []);
});

test('FR-146: the token list and :root agree, every token has a group and a label, and every use is listed', () => {
  assert.deepEqual(list.map((t) => t.token).sort(), Object.keys(defaults).sort());
  for (const t of list) {
    assert.equal(t.default, defaults[t.token], t.token);
    assert.ok(t.group && t.label, t.token);
  }
  const used = new Set([...outside.matchAll(/var\((--color-[a-z0-9-]+)/g)].map((m) => m[1]));
  const spectrum = readFileSync(new URL('./spectrum.js', import.meta.url), 'utf8');
  for (const m of spectrum.matchAll(/this\._token\('(--[a-z0-9-]+)'\)/g)) used.add(m[1]);
  for (const name of used) assert.ok(name in defaults, `${name} is used but has no default`);
  assert.equal([...spectrum.matchAll(/this\._token\('--color-wf-/g)].length, 6, 'the six canvas colours');
});
