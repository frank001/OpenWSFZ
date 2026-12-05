/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  contrastRatio, contrastWarnings, effectiveValues, entriesToSave, isColour, pickerValue, withPickedColour,
} from './paletteEditorLogic.js';

const tokens = JSON.parse(readFileSync(new URL('../palette-tokens.json', import.meta.url), 'utf8')).tokens;

test('FR-145: T14: contrast of known pairs; a low one is warned', () => {
  assert.equal(contrastRatio('#000', '#fff').toFixed(1), '21.0');
  assert.ok(contrastRatio('#777', '#888') < 4.5);
  assert.equal(contrastRatio('nonsense', '#fff'), null);

  const bad = contrastWarnings({ '--color-text': '#777', '--color-bg': '#888', '--color-surface': '#000',
    '--color-muted': '#000', '--color-accent': '#888' });
  assert.ok(bad.every((w) => w.ratio < 4.5));
  assert.ok(bad.some((w) => w.label === 'Text on background'));
  assert.ok(!bad.some((w) => w.label === 'Muted text on background'));
});

test('FR-145: the built-in colours raise no contrast warning', () => {
  assert.deepEqual(contrastWarnings(effectiveValues(tokens, {})), []);
});

test('FR-145: a translucent foreground is judged as painted over the background', () => {
  assert.equal(contrastRatio('rgba(255, 255, 255, 0)', '#000').toFixed(1), '1.0');
});

test('FR-145: the accepted colour forms', () => {
  for (const ok of ['#0af', '#00aaff', '#00aaff80', 'rgba(0, 0, 0, 0.5)']) assert.ok(isColour(ok), ok);
  for (const bad of ['', 'red', '#12345', 'rgb(0,0,0)', 'rgba(0,0,0,2)', 'rgba(999,0,0,1)']) assert.ok(!isColour(bad), bad);
});

test('FR-145: the picker shows the colour and keeps an alpha', () => {
  assert.equal(pickerValue('rgba(40, 160, 130, 0.18)'), '#28a082');
  assert.equal(withPickedColour('#fff', '#102030'), '#102030');
  assert.equal(withPickedColour('rgba(40, 160, 130, 0.18)', '#102030'), 'rgba(16, 32, 48, 0.18)');
});

test('FR-145: what is saved is what differs from built-in plus what the palette already set', () => {
  const values = effectiveValues(tokens, { '--color-bg': '#010101', '--color-text': '#e6edf3' });
  values['--color-accent'] = '#123456';
  assert.deepEqual(
    Object.keys(entriesToSave(tokens, values, { '--color-bg': '#010101', '--color-text': '#e6edf3' })).sort(),
    ['--color-accent', '--color-bg', '--color-text']);
});
